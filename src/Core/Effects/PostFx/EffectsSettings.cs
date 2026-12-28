using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Effects.Dlss;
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

    public CinematicSettings(SettingsSection effects, ClientSettingToggle cine)
    {
        Strength = effects.ClientLevel("CinematicStrength", 0.50f,
            "Overall strength of the cinematic look: split toning, midtone contrast, highlight rolloff, and lift/gain balance.",
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.GradeStrength, MfdStrings.Options.EffectsCinematicStrengthTip,
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Bloom = effects.ClientLevel("CinematicBloom", 0.35f,
            "Wide soft bloom halo around bright highlights such as sun glint, explosions, city and runway lights, and tracers. " +
            "Damped at night and never stacked on top of active night vision.",
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.CinematicBloom, MfdStrings.Options.EffectsCinematicBloomTip,
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Vignette = effects.ClientLevel("CinematicVignette", 0.25f,
            "Subtle lens falloff at the corners of the screen.",
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.LensVignette, MfdStrings.Options.EffectsCinematicVignetteTip,
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Grain = effects.ClientLevel("CinematicGrain", 0.15f,
            "Fine film grain texture, stronger in darker light.",
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.FilmGrain, MfdStrings.Options.EffectsCinematicGrainTip,
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);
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
/// The player's picture settings: the cinematic grade, custom contrast, saturation and warmth, building damage visuals and
/// the night vision look (GAME, WHITE, FUSED).
/// </summary>
internal sealed class EffectsSettings
{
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

    public EffectsSettings(ModuleContext ctx)
    {
        SettingsSection effects = ctx.Settings("Effects");

        ConfigEntry<bool> cineEntry = effects.ClientToggle("CinematicEnabled", false,
            "Sun- and weather-reactive cinematic grade: warm daylight or golden-hour glow, cool shadows, soft bloom " +
            "and highlight rolloff. Client-local. Does not conflict with G-LOC desaturation or night vision.",
            MfdStrings.Settings.CinematicGrade, MfdStrings.Options.EffectsCinematicEnabledTip,
            out ClientSettingToggle cine, SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        var cineBase = new CinematicSettings(effects, cine);
        Cinematic = new CinematicSettings(cineEntry, cineBase.Strength, cineBase.Bloom, cineBase.Vignette, cineBase.Grain);

        Enabled = effects.ClientToggle("Enabled", false,
            "Optional display colour grade: contrast, saturation and warmth. Leaves exposure and G-LOC untouched.",
            MfdStrings.Settings.CustomGrade, MfdStrings.Options.EffectsEnabledTip,
            out ClientSettingToggle grade, SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        Contrast = effects.ClientLevel("Contrast", 6f,
            "Contrast offset (-25 to +25) while Effects is enabled.",
            -25f, 25f, 1f, MfdStrings.Settings.Contrast, MfdStrings.Options.EffectsContrastTip,
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        Saturation = effects.ClientLevel("Saturation", 4f,
            "Saturation offset (-40 to +40) while Effects is enabled.",
            -40f, 40f, 1f, MfdStrings.Settings.Saturation, MfdStrings.Options.EffectsSaturationTip,
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        Temperature = effects.ClientLevel("Temperature", 4f,
            "Warmth offset (-30 cool to +30 warm) while Effects is enabled.",
            -30f, 30f, 1f, MfdStrings.Settings.Warmth, MfdStrings.Options.EffectsTemperatureTip,
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        ImpactScorchEnabled = ctx.Settings("Buildings").ClientToggle("ImpactScorchEnabled", true,
            "Enable client-side building damage visuals: breach decals, smoke, rubble collapse and ruin smoke.",
            MfdStrings.Settings.ImpactScorch, MfdStrings.Options.BuildingsImpactScorchEnabledTip,
            SettingsTab.Visuals, "WORLD FX", ClientPreset.Light);

        NightVisionLook = ctx.Settings("QoL").ClientChoice("NightVisionLook", NvgLook.WhitePhosphor,
            "Night vision look: Vanilla keeps the game's green filter; WhitePhosphor uses crisp white-phosphor with auto-gating; " +
            "Fused adds amber thermal highlights on engines and vehicles.",
            MfdStrings.Settings.NightVision, MfdStrings.Options.QoLNightVisionLookTip,
            new[] { MfdStrings.Settings.Game, MfdStrings.Settings.White, MfdStrings.Settings.Fused }, SettingsTab.Hud, "FLIGHT AIDS");

        // DLSS SR/DLAA, NR & FG integration powered by UnityRHI / UnityDLSSNR by KuanMi (MIT License) & NVIDIA NGX.
        SettingsSection dlss = ctx.Settings("Dlss");
        const string dlssSection = "DLSS & UPSCALING";

        DlssMode = dlss.ClientChoice("Mode", Dlss.DlssMode.Quality,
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
            SettingsTab.Performance, dlssSection, v => Mathf.RoundToInt(v * 100f) + "%", gate: DlssService.GetModeGate, visible: () => DlssService.ShowSrSubSettings);

        DlssMipBias = dlss.ClientToggle("MipBias", true,
            "Apply NVIDIA-recommended negative mipmap LOD bias on world textures during DLSS upscaling.",
            MfdStrings.Settings.DlssMipBias, MfdStrings.SettingsUi.TipDlssMipBias,
            SettingsTab.Performance, dlssSection, gate: DlssService.GetModeGate, visible: () => DlssService.ShowSrSubSettings);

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
    }
}
