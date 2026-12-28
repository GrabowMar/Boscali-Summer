using BoscaliSummer.Core.Ui;
using BepInEx.Configuration;
using UnityEngine;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

/// <summary>
/// The Comms config: how long pings, labels and drawings last and what the host allows, plus each player's own map, HUD,
/// sound and draw key choices.
/// </summary>
internal sealed class CommsSettings
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<int> PingSeconds { get; }
    public ConfigEntry<int> StickerSeconds { get; }
    public ConfigEntry<int> DrawingSeconds { get; }
    public ConfigEntry<bool> AllowAllChannel { get; }
    public ConfigEntry<bool> AllowDrawing { get; }
    public ConfigEntry<bool> ShowOnMap { get; }
    public ConfigEntry<bool> HudNotices { get; }
    public ConfigEntry<bool> CockpitPingMarkers { get; }
    public ConfigEntry<bool> PingSound { get; }
    public ConfigEntry<KeyCode> DrawHoldKey { get; }

    public CommsSettings(ModuleContext ctx)
    {
        SettingsSection s = ctx.Settings("Comms");
        Enabled = s.Switch("Enabled", true,
            "Run the COM bezel screen: shared map pings, drawings and labels, brevity " +
            "calls between players. On the host this also stops relaying " +
            "everyone's comms; on a client it hides the screen and the overlays.");

        PingSeconds = s.HostNumber(4, "PingSeconds", 60, 10, 600, 10,
            "How long a map ping stays up. Host-authoritative.",
            MfdStrings.Settings.PingLife, "How long a map ping stays up.",
            v => v.ToString("0") + " s", tableSection: "COMMS");
        DrawingSeconds = s.HostNumber(5, "DrawingSeconds", 1200, 30, 3600, 60,
            "How long drawn strokes and shapes stay on the map. Host-authoritative.",
            MfdStrings.Settings.DrawingLife, "How long drawings and shapes stay on the map.",
            FormatLife, tableSection: "COMMS");
        StickerSeconds = s.HostNumber(6, "StickerSeconds", 900, 30, 3600, 60,
            "How long text labels stay on the map. Host-authoritative.",
            MfdStrings.Settings.LabelLife, "How long text labels stay on the map.",
            FormatLife, tableSection: "COMMS");
        AllowAllChannel = s.HostToggle(1, "AllowAllChannel", true,
            "Let players post to ALL, which the other side sees too. Off keeps every ping, " +
            "drawing and label inside each team. Host-authoritative.",
            MfdStrings.Settings.AllChannel,
            "Let players post to everyone, the other side included. Off keeps all comms inside each team.",
            tableSection: "COMMS");
        AllowDrawing = s.HostToggle(2, "AllowDrawing", true,
            "Let players draw strokes and shapes on the shared map. Pings and labels " +
            "stay available either way. Host-authoritative.",
            MfdStrings.Settings.MapDrawing, "Let players draw strokes and shapes on the shared map.",
            tableSection: "COMMS");

        ShowOnMap = s.ClientToggle("ShowOnMap", true,
            "Draw shared comms on your tactical map. Client-local.",
            MfdStrings.Settings.MapInk, "Show pings, markers and drawings on the map.",
            SettingsTab.Hud, "COMMS");
        CockpitPingMarkers = s.ClientToggle("CockpitPingMarkers", true,
            "Project recent pings into the cockpit view as markers with range, so a teammate's " +
            "SAM call can be found without opening the map. Client-local.",
            MfdStrings.Settings.CockpitPings, "Show pings as markers in the cockpit view.",
            SettingsTab.Hud, "COMMS");
        HudNotices = s.ClientToggle("HudNotices", true,
            "Show teammates' pings and calls as cockpit HUD notices. Client-local.",
            MfdStrings.Settings.HudNotices, "Post comms messages on the TAC BOARD notice line.",
            SettingsTab.Hud, "COMMS");
        PingSound = s.ClientToggle("PingSound", true,
            "Play a short tick when a ping or call arrives. Client-local.",
            MfdStrings.Settings.PingSound, "A short tone when a ping arrives.",
            SettingsTab.Hud, "COMMS");
        DrawHoldKey = s.Key("DrawHoldKey", KeyCode.LeftShift,
            "Hold this key and left-drag on the open map to draw with the current pen, without " +
            "opening COM first. None disables it. Client-local.",
            MfdStrings.Settings.DrawKey, "Hold to draw on the map while COM or MAP TOOLS is open.",
            onPrompt: false);
    }

    private static string FormatLife(int v) =>
        v < 60 ? v + " s" : v % 60 == 0 ? (v / 60) + " min" : (v / 60f).ToString("0.0") + " min";
}
