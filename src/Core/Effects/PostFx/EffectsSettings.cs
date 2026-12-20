using BepInEx.Configuration;
using UnityEngine;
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
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.GradeStrength, "Overall strength of the cinematic colour grade.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Bloom = effects.ClientLevel("CinematicBloom", 0.35f,
            "Wide soft bloom halo around bright highlights such as sun glint, explosions, city and runway lights, and tracers. " +
            "Damped at night and never stacked on top of active night vision.",
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.CinematicBloom, "Wide halo around bright sunlight, explosions and tracers.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Vignette = effects.ClientLevel("CinematicVignette", 0.25f,
            "Subtle lens falloff at the corners of the screen.",
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.LensVignette, "Corner darkening on the world camera.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Grain = effects.ClientLevel("CinematicGrain", 0.15f,
            "Fine film grain texture, stronger in darker light.",
            0.00f, 1.00f, 0.05f, MfdStrings.Settings.FilmGrain, "Fine film grain, stronger in dim light.",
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

internal sealed class EffectsSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public CinematicSettings Cinematic { get; }
    public ConfigEntry<float> Contrast { get; }
    public ConfigEntry<float> Saturation { get; }
    public ConfigEntry<float> Temperature { get; }
    public ConfigEntry<bool> ImpactScorchEnabled { get; }
    public ConfigEntry<bool> PseudoVolumeSmoke { get; }
    public ConfigEntry<NvgLook> NightVisionLook { get; }

    public EffectsSettings(ModuleContext ctx)
    {
        SettingsSection effects = ctx.Settings("Effects");

        ConfigEntry<bool> cineEntry = effects.ClientToggle("CinematicEnabled", false,
            "Sun- and weather-reactive cinematic grade: warm daylight or golden-hour glow, cool shadows, soft bloom " +
            "and highlight rolloff. Client-local. Does not conflict with G-LOC desaturation or night vision.",
            MfdStrings.Settings.CinematicGrade, "Sun- and weather-reactive colour grade, bloom and highlight rolloff.",
            out ClientSettingToggle cine, SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        var cineBase = new CinematicSettings(effects, cine);
        Cinematic = new CinematicSettings(cineEntry, cineBase.Strength, cineBase.Bloom, cineBase.Vignette, cineBase.Grain);

        Enabled = effects.ClientToggle("Enabled", false,
            "Optional display colour grade: contrast, saturation and warmth. Leaves exposure and G-LOC untouched.",
            MfdStrings.Settings.CustomGrade, "Manual contrast, saturation and warmth offsets on top of the game image.",
            out ClientSettingToggle grade, SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        Contrast = effects.ClientLevel("Contrast", 6f,
            "Contrast offset (-25 to +25) while Effects is enabled.",
            -25f, 25f, 1f, MfdStrings.Settings.Contrast, "Image contrast offset.",
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        Saturation = effects.ClientLevel("Saturation", 4f,
            "Saturation offset (-40 to +40) while Effects is enabled.",
            -40f, 40f, 1f, MfdStrings.Settings.Saturation, "Colour saturation offset.",
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        Temperature = effects.ClientLevel("Temperature", 4f,
            "Warmth offset (-30 cool to +30 warm) while Effects is enabled.",
            -30f, 30f, 1f, MfdStrings.Settings.Warmth, "White-balance warmth (cool blue to warm amber).",
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        ImpactScorchEnabled = ctx.Settings("Buildings").ClientToggle("ImpactScorchEnabled", true,
            "Enable client-side building damage visuals: breach decals, smoke, rubble collapse and ruin smoke.",
            MfdStrings.Settings.ImpactScorch, "Blast marks, breach smoke, building collapse and lingering ruin plumes.",
            SettingsTab.Visuals, "WORLD FX", ClientPreset.Light);

        PseudoVolumeSmoke = effects.ClientToggle("PseudoVolumeSmoke", true,
            "Replace base-game particle smoke with one unified wind- and blast-reactive lit pseudo-volume shader.",
            "PSEUDO-VOLUME SMOKE", "Unified lit, wind-advected, blast-reactive shader across base-game smoke.",
            SettingsTab.Visuals, "WORLD FX", ClientPreset.Light);

        NightVisionLook = ctx.Settings("QoL").ClientChoice("NightVisionLook", NvgLook.WhitePhosphor,
            "Night vision look: Vanilla keeps the game's green filter; WhitePhosphor uses crisp white-phosphor with auto-gating; " +
            "Fused adds amber thermal highlights on engines and vehicles.",
            MfdStrings.Settings.NightVision, "GAME keeps green night vision. WHITE is crisp white-phosphor with auto-gating. FUSED overlays amber thermal on engines and vehicles.",
            new[] { MfdStrings.Settings.Game, MfdStrings.Settings.White, MfdStrings.Settings.Fused }, SettingsTab.Hud, "FLIGHT AIDS");
    }
}
