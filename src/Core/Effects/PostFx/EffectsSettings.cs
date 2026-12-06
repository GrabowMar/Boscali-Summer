using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Effects.PostFx;

internal enum EdgeSmoothing : byte { Game, Smaa }

internal enum CinematicLook { Atmospheric, Realistic, Tactical }

internal enum NvgLook { Vanilla, WhitePhosphor, Fused }

internal sealed class CinematicSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<float> Strength { get; }
    public ConfigEntry<float> Bloom { get; }
    public ConfigEntry<CinematicLook> Look { get; }
    public ConfigEntry<float> Vignette { get; }
    public ConfigEntry<float> Grain { get; }

    public CinematicSettings(SettingsSection effects, ClientSettingToggle cine)
    {
        Look = effects.ClientChoice("CinematicLook", CinematicLook.Atmospheric,
            "Look preset for the cinematic colour grade. Atmospheric keeps Boscali's warm gold/cobalt contrast; " +
            "Realistic narrows the lift and pulls back golden-hour glow; Tactical lowers lift and pulls back glow for long-range reading.",
            "LOOK", "ATMOSPHERIC: warm gold and cobalt contrast. REALISTIC: closer to daylight. TACTICAL: flatter for target reading.",
            new[] { "ATMOSPHERIC", "REALISTIC", "TACTICAL" }, SettingsTab.Visuals, "COLOUR GRADE", requires: cine);

        Strength = effects.ClientLevel("CinematicStrength", 0.50f,
            "Overall strength of the cinematic look: split toning, midtone contrast, highlight rolloff, and lift/gain balance.",
            0.00f, 1.00f, 0.05f, "GRADE STRENGTH", "Overall strength of the cinematic colour grade.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Bloom = effects.ClientLevel("CinematicBloom", 0.35f,
            "Wide soft bloom halo around bright highlights (sun glint, explosions, city/runway lights, tracers). " +
            "Automatically damped at night and never stacked on top of active night vision.",
            0.00f, 1.00f, 0.05f, "CINEMATIC BLOOM", "Wide halo around bright sunlight, explosions and tracers.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Vignette = effects.ClientLevel("CinematicVignette", 0.25f,
            "Subtle lens falloff at the corners of the screen.",
            0.00f, 1.00f, 0.05f, "LENS VIGNETTE", "Corner darkening on the world camera.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);

        Grain = effects.ClientLevel("CinematicGrain", 0.15f,
            "Fine film grain texture scaled smoothly in darker light.",
            0.00f, 1.00f, 0.05f, "FILM GRAIN", "Fine film grain, stronger in dim light.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: cine);
    }

    internal CinematicSettings(ConfigEntry<bool> enabled, ConfigEntry<float> strength, ConfigEntry<float> bloom,
        ConfigEntry<CinematicLook> look, ConfigEntry<float> vignette, ConfigEntry<float> grain)
    {
        Enabled = enabled;
        Strength = strength;
        Bloom = bloom;
        Look = look;
        Vignette = vignette;
        Grain = grain;
    }
}

internal sealed class EffectsSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> Dithering { get; }
    public ConfigEntry<EdgeSmoothing> EdgeSmoothing { get; }
    public CinematicSettings Cinematic { get; }
    public ConfigEntry<float> Contrast { get; }
    public ConfigEntry<float> Saturation { get; }
    public ConfigEntry<float> Temperature { get; }
    public ConfigEntry<bool> SharpenEnabled { get; }
    public ConfigEntry<float> SharpenStrength { get; }
    public ConfigEntry<bool> ImpactScorchEnabled { get; }
    public ConfigEntry<NvgLook> NightVisionLook { get; }

    public EffectsSettings(ModuleContext ctx)
    {
        SettingsSection effects = ctx.Settings("Effects");

        ConfigEntry<bool> cineEntry = effects.ClientToggle("CinematicEnabled", false,
            "Sun- and weather-reactive cinematic grade (warm daylight/golden-hour glow, cool shadows, soft bloom, " +
            "and highlight rolloff). Client-local; never fights G-LOC desaturation or night vision.",
            "CINEMATIC GRADE", "Sun- and weather-reactive colour grade, bloom and highlight rolloff.",
            out ClientSettingToggle cine, SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        var cineBase = new CinematicSettings(effects, cine);
        Cinematic = new CinematicSettings(cineEntry, cineBase.Strength, cineBase.Bloom, cineBase.Look, cineBase.Vignette, cineBase.Grain);

        Dithering = effects.ClientToggle("Dithering", true,
            "Apply URP blue-noise dithering on the flight camera stack to soften 8-bit sky and fog banding. " +
            "Off restores the game's setting.",
            "SKY DITHER", "Smooth sky and haze gradients with blue-noise dithering so dark bands do not step.",
            SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        EdgeSmoothing = effects.ClientChoice("EdgeSmoothing", PostFx.EdgeSmoothing.Game,
            "Flight camera edge smoothing: Game keeps the native anti-aliasing setting; " +
            "Smaa enables built-in URP High SMAA (adds GPU cost).",
            "EDGE SMOOTHING", "GAME keeps the game's anti-aliasing. SMAA turns on built-in edge smoothing (higher GPU cost).",
            new[] { "GAME", "SMAA" }, SettingsTab.Visuals, "COLOUR GRADE",
            presets: new PostFx.EdgeSmoothing?[] { PostFx.EdgeSmoothing.Smaa, PostFx.EdgeSmoothing.Game, PostFx.EdgeSmoothing.Game });

        Enabled = effects.ClientToggle("Enabled", false,
            "Optional display colour grade: contrast, saturation and warmth. Leaves exposure and G-LOC untouched.",
            "CUSTOM GRADE", "Manual contrast, saturation and warmth offsets on top of the game image.",
            out ClientSettingToggle grade, SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        Contrast = effects.ClientLevel("Contrast", 6f,
            "Contrast offset (-25 to +25) while Effects is enabled.",
            -25f, 25f, 1f, "CONTRAST", "Image contrast offset.",
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        Saturation = effects.ClientLevel("Saturation", 4f,
            "Saturation offset (-40 to +40) while Effects is enabled.",
            -40f, 40f, 1f, "SATURATION", "Colour saturation offset.",
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        Temperature = effects.ClientLevel("Temperature", 4f,
            "Warmth offset (-30 cool to +30 warm) while Effects is enabled.",
            -30f, 30f, 1f, "WARMTH", "White-balance warmth (cool blue to warm amber).",
            SettingsTab.Visuals, "COLOUR GRADE", v => v.ToString("+0;-0;0"), requires: grade);

        SharpenEnabled = effects.ClientToggle("SharpenEnabled", true,
            "Apply a crisp contrast-adaptive sharpening pass (FSR RCAS) to the flight view.",
            "SHARPENING", "Crisp contrast-adaptive sharpening on the flight view.",
            out ClientSettingToggle sharp, SettingsTab.Visuals, "COLOUR GRADE", ClientPreset.Light);

        SharpenStrength = effects.ClientLevel("SharpenStrength", 0.35f,
            "Sharpening strength while SharpenEnabled is on (0.00 off to 1.00 maximum).",
            0.00f, 1.00f, 0.05f, "SHARPEN STRENGTH", "Strength of the sharpening pass.",
            SettingsTab.Visuals, "COLOUR GRADE", v => Mathf.RoundToInt(v * 100f) + "%", requires: sharp);

        ImpactScorchEnabled = ctx.Settings("Buildings").ClientToggle("ImpactScorchEnabled", true,
            "Enable client-side building damage visuals: breach decals, smoke, rubble collapse and ruin smoke.",
            "IMPACT SCORCH", "Blast marks, breach smoke, building collapse and lingering ruin plumes.",
            SettingsTab.Visuals, "WORLD FX", ClientPreset.Light);

        NightVisionLook = ctx.Settings("QoL").ClientChoice("NightVisionLook", NvgLook.WhitePhosphor,
            "Night vision look: Vanilla keeps the game's green filter; WhitePhosphor uses crisp white-phosphor with auto-gating; " +
            "Fused adds amber thermal highlights on engines and vehicles.",
            "NIGHT VISION", "GAME keeps green night vision. WHITE is crisp white-phosphor with auto-gating. FUSED overlays amber thermal on engines and vehicles.",
            new[] { "GAME", "WHITE", "FUSED" }, SettingsTab.Hud, "FLIGHT AIDS");
    }
}
