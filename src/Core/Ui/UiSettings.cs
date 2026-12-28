using BepInEx.Configuration;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Declares the player's config entries for panel looks: colour theme and custom hues, reduced motion, footer clock, hover
/// help, panel opacity and interface click volume.
/// </summary>
internal sealed class UiSettings
{
    public ConfigEntry<AvThemeId> AvionicsTheme { get; }
    public ConfigEntry<string> Language { get; }
    public ConfigEntry<bool> AvionicsReducedMotion { get; }
    public ConfigEntry<bool> PanelClock { get; }
    public ConfigEntry<bool> PanelHoverHelp { get; }
    public ConfigEntry<float> AvionicsCustomKeyHue { get; }
    public ConfigEntry<float> AvionicsCustomGlassHue { get; }
    public ConfigEntry<float> AvionicsCustomGlassTint { get; }

    public ConfigEntry<float> DeckOpacity { get; }
    public ConfigEntry<float> UiSoundVolume { get; }

    public UiSettings(SettingsRegistry settings)
    {
        SettingsSection av = settings.Section("Avionics");
        SettingsSection cmd = settings.Section("Command");

        AvionicsCustomKeyHue = av.Entry("CustomKeyHue", 190f,
            "Custom scheme: hue of keys and selection, in degrees.", new AcceptableValueRange<float>(0f, 360f));
        AvionicsCustomGlassHue = av.Entry("CustomGlassHue", 200f,
            "Custom scheme: hue of the panel glass, in degrees.", new AcceptableValueRange<float>(0f, 360f));
        AvionicsCustomGlassTint = av.Entry("CustomGlassTint", 0.6f,
            "Custom scheme: how much of its hue the panel glass carries (0 = neutral grey).", new AcceptableValueRange<float>(0f, 1f));

        Language = av.Entry("Language", MfdStrings.English,
            "Language of the mod's wording: en, de, fr, pl, pt-BR, ru, zh-CN, or the name of your own file in BepInEx/config/BoscaliSummer/lang.");
        AvionicsTheme = av.Entry("Theme", AvThemeId.Tactical,
            "Panel color theme: Tactical (TACTICAL, smoked command-table glass), Portal, Steel, Ace, Phosphor, FieldOps (FIELD OPS), Amber (AMBER CRT), Glass (GLASS MFD), NightOps (NIGHT OPS), Custom (built from the three Custom* keys). Unknown saved names fall back to Tactical.");
        AvionicsReducedMotion = av.Entry("ReducedMotion", false,
            "Snap every panel animation to its end state.");
        PanelClock = av.Entry("PanelClock", true, "Show the mission clock, local time and network column in the console footer.");
        PanelHoverHelp = av.Entry("PanelHoverHelp", true, "Show short tips when you pause over panel controls.");

        DeckOpacity = cmd.Entry("DeckOpacity", 0.95f,
            "Opacity of MFD panels and their backdrop (0.1 = see-through, 1.0 = solid).", new AcceptableValueRange<float>(0.10f, 1.0f));
        UiSoundVolume = cmd.Entry("UiSoundVolume", .7f,
            "Volume of Boscali avionics control feedback; zero mutes it.", new AcceptableValueRange<float>(0f, 1f));
    }
}
