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
            MfdStrings.Options.CompatibilityUiPlusLinkTip,
            out ClientSettingToggle uiPlus, SettingsTab.Compat, UiPlus, gate: uiPlusGate);
        UiPlusHud = s.ClientToggle("UiPlusHud", true,
            "Turn off Boscali's flight HUD (TAC BOARD, visor, arcs, brow, alerts, third-person cluster and external HUD) while UIPlus is installed, and let UIPlus draw it.",
            MfdStrings.Settings.UiplusHud,
            MfdStrings.Options.CompatibilityUiPlusHudTip,
            SettingsTab.Compat, UiPlus, requires: uiPlus, gate: uiPlusGate);
        UiPlusExtraOverlays = s.ClientToggle("UiPlusExtraOverlays", false,
            "Also turn off Boscali's extra HUD-space overlays (chatter strip, wing panel/tint, ace hunt, contract, comms markers, LZ cue, drone feed, AR approach, visor overlay, terrain ghost) while UIPlus is installed.",
            MfdStrings.Settings.ExtraOverlays,
            MfdStrings.Options.CompatibilityUiPlusExtraOverlaysTip,
            SettingsTab.Compat, UiPlus, requires: uiPlus, gate: uiPlusGate);
    }
}
