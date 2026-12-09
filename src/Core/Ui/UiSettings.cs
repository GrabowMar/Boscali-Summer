using BepInEx.Configuration;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed class UiSettings
{
    public ConfigEntry<AvThemeId> AvionicsTheme { get; }
    public ConfigEntry<AvFxTier> AvionicsFxTier { get; }
    public ConfigEntry<bool> AvionicsBlurBehind { get; }
    public ConfigEntry<bool> AvionicsReducedMotion { get; }
    public ConfigEntry<bool> PanelGrid { get; }
    public ConfigEntry<bool> PanelOrders { get; }
    public ConfigEntry<bool> PanelClock { get; }
    public ConfigEntry<bool> PanelHoverHelp { get; }
    public ConfigEntry<float> AvionicsCustomKeyHue { get; }
    public ConfigEntry<float> AvionicsCustomGlassHue { get; }
    public ConfigEntry<float> AvionicsCustomGlassTint { get; }

    public ConfigEntry<bool> DisplayEffects { get; }
    public ConfigEntry<bool> DisplayAutoLight { get; }
    public ConfigEntry<float> DisplayGlass { get; }
    public ConfigEntry<float> DisplayScanlines { get; }
    public ConfigEntry<float> DisplayVignette { get; }
    public ConfigEntry<float> DisplayLife { get; }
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

        AvionicsTheme = av.Entry("Theme", AvThemeId.Tactical,
            "Panel color theme: Tactical (TACTICAL, smoked command-table glass), Portal, Steel, Ace, Phosphor, FieldOps (FIELD OPS), Amber (AMBER CRT), Glass (GLASS MFD), NightOps (NIGHT OPS), Custom (built from the three Custom* keys). Unknown saved names fall back to Tactical.");
        AvionicsFxTier = av.Entry("FxTier", AvFxTier.Lite,
            "Panel effects: Off (none), Lite (glass and static glow), Full (shine, scan-in, alerts, EMP glitch).");
        AvionicsBlurBehind = av.Entry("FrostedGlass", false,
            "Frosted glass: the blurred world shows faintly through the MFD deck, its panels and floating windows (~0.4 ms GPU). Off = plain tinted glass.");
        AvionicsReducedMotion = av.Entry("ReducedMotion", false,
            "Snap every panel animation to its end state.");
        PanelGrid = av.Entry("PanelGrid", true, "Faint grid crosses in the empty part of each console page.");
        PanelOrders = av.Entry("PanelOrders", true, "Show each page's standing orders (SOP) in the console footer.");
        PanelClock = av.Entry("PanelClock", true, "Show the mission clock, local time and network column in the console footer.");
        PanelHoverHelp = av.Entry("PanelHoverHelp", true, "Show a control's help (TIP) in the console footer while the pointer is over it.");

        DisplayLife = cmd.Entry("DisplayLife", 0.5f,
            "Live signal on the maximized MFD: a brief edge commissioning sweep, slow refresh band and stronger interference. Content remains readable when opening. 0 keeps the display still.", new AcceptableValueRange<float>(0f, 1f));
        DisplayEffects = cmd.Entry("DisplayEffects", true,
            "Enable client-local MFD glass and display overlays. OFF gives a clean display.");
        DisplayAutoLight = cmd.Entry("DisplayAutoLight", true,
            "Adjust glass reflection strength to ambient lighting.");
        DisplayGlass = cmd.Entry("DisplayGlass", 0.5f,
            "MFD glass reflection strength.", new AcceptableValueRange<float>(0f, 1f));
        DisplayScanlines = cmd.Entry("DisplayScanlines", 0f,
            "Static CRT scanline strength over the maximized MFD; no flicker.", new AcceptableValueRange<float>(0f, 1f));
        DisplayVignette = cmd.Entry("DisplayVignette", 0.35f,
            "Soft edge shading over the maximized MFD.", new AcceptableValueRange<float>(0f, 1f));
        DeckOpacity = cmd.Entry("DeckOpacity", 0.95f,
            "Opacity of MFD panels and their backdrop (0.1 = see-through, 1.0 = solid).", new AcceptableValueRange<float>(0.10f, 1.0f));
        UiSoundVolume = cmd.Entry("UiSoundVolume", .7f,
            "Volume of Boscali avionics control feedback; zero mutes it.", new AcceptableValueRange<float>(0f, 1f));
    }
}
