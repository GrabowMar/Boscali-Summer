using BoscaliSummer.Core.Ui;
using System;
using BepInEx.Configuration;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

internal enum RainOwner { Boscali, NoAtmoFx }

internal enum OverlapOwner { Boscali, Kelly }

/// <summary>
/// The switches on the compatibility settings tab that say whether Boscali or another installed mod draws sky, rain,
/// contrails or HUD, greyed out without that mod.
/// </summary>
internal sealed class CompatibilitySettings
{
    public ConfigEntry<bool> NoAtmoFxLink { get; }
    public ConfigEntry<bool> NoAtmoFxSky { get; }
    public ConfigEntry<bool> WeatherLink { get; }
    public ConfigEntry<RainOwner> Rain { get; }
    public ConfigEntry<bool> KellyLink { get; }
    public ConfigEntry<OverlapOwner> Overlaps { get; }
    public ConfigEntry<bool> MoveKeys { get; }
    public ConfigEntry<bool> Expansion2082Link { get; }
    public ConfigEntry<bool> ShipHaze { get; }
    public ConfigEntry<bool> ShipAaRules { get; }
    public ConfigEntry<bool> UiPlusLink { get; }
    public ConfigEntry<bool> UiPlusHud { get; }
    public ConfigEntry<bool> UiPlusExtraOverlays { get; }

    public CompatibilitySettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Compatibility");
        const string Atmo = "NOATMOFX", Kelly = "KELLY'S FX", Keys = "KEY CLASHES", Expansion = "EXPANSION 2082", UiPlus = "UIPLUS";

        Func<string> noAtmoGate = () => ForeignMods.Find(ForeignMods.NoAtmoFx) == null ? "NoAtmoFX is not installed." : null;
        Func<string> kellyGate = () => CompatService.KellyInstalled ? null : "Kelly's Client Effects is not installed.";
        Func<string> expansionGate = () => ForeignMods.Find(ForeignMods.Expansion2082) == null ? "Expansion2082 is not installed." : null;
        Func<string> uiPlusGate = () => ForeignMods.Find(ForeignMods.UiPlus) == null ? "UIPlus is not installed." : null;
        Func<string> keysGate = () => ForeignMods.Find(ForeignMods.NoAtmoFx) == null ? "No installed mod's keys clash with Boscali's." : null;

        NoAtmoFxLink = s.ClientToggle("NoAtmoFxLink", true,
            "When NoAtmoFX is installed, share the sky with it through the switches below. When off, Boscali ignores it.",
            MfdStrings.Settings.NoatmofxLink,
            "Share the sky with NoAtmoFX (volumetric clouds). When off, Boscali ignores it and both may draw clouds.",
            out ClientSettingToggle atmo, SettingsTab.Compat, Atmo, gate: noAtmoGate);
        NoAtmoFxSky = s.ClientToggle("NoAtmoFxSky", true,
            "NoAtmoFX draws the clouds; Boscali's volumetric clouds, sun shafts, lightning and thunder turn off while NoAtmoFX's clouds are on.",
            MfdStrings.Settings.NoatmofxSky,
            "NoAtmoFX draws the clouds; Boscali's clouds, sun shafts, lightning and thunder turn off while its clouds are on (F10).",
            SettingsTab.Compat, Atmo, requires: atmo, gate: noAtmoGate);
        WeatherLink = s.ClientToggle("WeatherLink", true,
            "Set NoAtmoFX's weather (its ConditionsOverride) from Boscali's weather at the camera, so its clouds follow fronts and storms. Put back to the mission's own (-1) when the link stops.",
            MfdStrings.Settings.WeatherLink,
            "NoAtmoFX's clouds follow Boscali's weather where you fly: fronts, overcast and storms. Off restores the mission's weather.",
            SettingsTab.Compat, Atmo, requires: atmo, gate: noAtmoGate);
        Rain = s.ClientChoice("Rain", RainOwner.Boscali,
            "Who draws rain and canopy rain. With Boscali, NoAtmoFX's near-camera rain and rain on the glass are switched off, and its cloud mist and frost stay. With NoAtmoFx, Boscali's rain visuals are switched off.",
            MfdStrings.Settings.Rain,
            "Who draws rain and canopy rain. BOSCALI keeps NoAtmoFX's cloud mist and frost on the glass, without its rain.",
            new[] { MfdStrings.Settings.Boscali, MfdStrings.Settings.Noatmofx }, SettingsTab.Compat, Atmo, requires: atmo, gate: noAtmoGate);

        KellyLink = s.ClientToggle("KellyLink", true,
            "When the parts of Kelly's Client Effects that run beside Boscali are installed (KROP effects, airfield lighting, missile boom), share the overlaps.",
            MfdStrings.Settings.KellySLink,
            "Share the effects both packs have with Kelly's Client Effects. Its core, weather and cockpit parts step aside for Boscali on their own.",
            out ClientSettingToggle kelly, SettingsTab.Compat, Kelly, gate: kellyGate);
        Overlaps = s.ClientChoice("Overlaps", OverlapOwner.Boscali,
            "Who draws the effects both packs have (contrails, dust wake, bullet cracks, airfield lights, missile boom); the other side's copy is switched off.",
            MfdStrings.Settings.Overlaps,
            "Who draws contrails, dust wake, bullet cracks, airfield lights and the missile boom. The other side's copy is switched off.",
            new[] { MfdStrings.Settings.Boscali, MfdStrings.Settings.KellyS }, SettingsTab.Compat, Kelly, requires: kelly, gate: kellyGate);

        Expansion2082Link = s.ClientToggle("Expansion2082Link", true,
            "When the Expansion2082 ship pack is installed, control its switches below from SET. When off, Boscali leaves its config alone.",
            MfdStrings.Settings.ExpansionLink,
            "Control the Expansion2082 ship pack's switches from here. Its ships, carrier and catapult work beside Boscali as they are; off leaves its config alone.",
            out ClientSettingToggle expansion, SettingsTab.Compat, Expansion, gate: expansionGate);
        ShipHaze = s.ClientToggle("ShipHaze", true,
            "Expansion2082's engine haze on its ships (Haze/Sweat).",
            MfdStrings.Settings.ShipHaze,
            "Engine haze on Expansion2082's ships when they run fast or come under attack.",
            SettingsTab.Compat, Expansion, requires: expansion, gate: expansionGate);
        ShipAaRules = s.ClientToggle("ShipAaRules", true,
            "Expansion2082's ship missile-defence rules: one interceptor per inbound missile, ships mind only their own missiles, gun shells do not count as missile attacks.",
            MfdStrings.Settings.ShipAaRules,
            "Expansion2082's ship missile defence: one interceptor per inbound missile and no wasted shots. When off, ships fire as vanilla does, under Boscali's combat rules.",
            SettingsTab.Compat, Expansion, requires: expansion, gate: expansionGate);

        UiPlusLink = s.ClientToggle("UiPlusLink", true,
            "When UIPlus is installed, share the HUD with it through the switches below. When off, Boscali ignores it and both may draw HUD elements.",
            MfdStrings.Settings.UiplusLink,
            "Share the HUD with UIPlus. When off, Boscali ignores it and both mods may draw flight HUD elements.",
            out ClientSettingToggle uiPlus, SettingsTab.Compat, UiPlus, gate: uiPlusGate);
        UiPlusHud = s.ClientToggle("UiPlusHud", true,
            "Turn off Boscali's flight HUD (TAC BOARD, visor, arcs, brow, alerts, third-person cluster and external HUD) while UIPlus is installed, and let UIPlus draw it.",
            MfdStrings.Settings.UiplusHud,
            "UIPlus draws the flight HUD; Boscali's TAC BOARD, visor, arcs, brow, alerts, third-person cluster and external HUD turn off.",
            SettingsTab.Compat, UiPlus, requires: uiPlus, gate: uiPlusGate);
        UiPlusExtraOverlays = s.ClientToggle("UiPlusExtraOverlays", false,
            "Also turn off Boscali's extra HUD-space overlays (chatter strip, wing panel/tint, ace hunt, contract, comms markers, LZ cue, drone feed, AR approach, visor overlay, terrain ghost) while UIPlus is installed.",
            MfdStrings.Settings.ExtraOverlays,
            "Also hide Boscali's extra HUD overlays (chatter strip, wing panel, ace hunt, contracts, comms markers, LZ cue, drone feed, AR approach, visor glass, terrain ghost).",
            SettingsTab.Compat, UiPlus, requires: uiPlus, gate: uiPlusGate);

        MoveKeys = s.ClientToggle("MoveKeys", true,
            "Move another mod's plain key that clashes with a Boscali key to a Ctrl chord (Alt for F8, which Kelly's panel takes with Ctrl), once.",
            MfdStrings.Settings.MoveClashingKeys,
            "A NoAtmoFX key on one of ours moves to a Ctrl chord (F8: Alt). Boscali's own keys ignore Ctrl and Alt chords, so Kelly's Ctrl+F8 panel is safe.",
            SettingsTab.Compat, Keys, requires: atmo, gate: keysGate);
    }
}
