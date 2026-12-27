using BoscaliSummer.Core.Ui;
using System;
using BepInEx.Configuration;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

internal sealed class CompatibilitySettings
{
    public ConfigEntry<bool> UiPlusLink { get; }
    public ConfigEntry<bool> UiPlusHud { get; }
    public ConfigEntry<bool> UiPlusExtraOverlays { get; }

    public CompatibilitySettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Compatibility");
        const string UiPlus = "UIPLUS";

        Func<string> uiPlusGate = () => ForeignMods.Find(ForeignMods.UiPlus) == null ? "UIPlus is not installed." : null;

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
    }
}
