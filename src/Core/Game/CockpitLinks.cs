using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static class VisorEvents
{
    public static int HitSerial;
    public static float EmpUntil;

    public static void Hit() => HitSerial++;
}

internal static class NightVisionLink
{
    private static readonly string[] Legends = { "NVG A", "NVG 1", "NVG 2", "NVG 3" };

    public static bool OwnsGain;
    public static bool Gating;
    public static int GainStep;

    public static string Legend => !OwnsGain ? "NVG" : Gating ? "NVG GATE" : Legends[GainStep & 3];

    public static void CycleGain() => GainStep = (GainStep + 1) & 3;
}

/// <summary>
/// Says whether the mod may draw HUD overlays now: not with the big map open, the game paused, cinematic mode on, the HUD
/// hidden or the overlays left to UIPlus.
/// </summary>
internal static class CockpitOverlayGate
{
    /// <summary>The HUD is off: the pilot wants a clear view, or the quick map fills it.</summary>
    public static bool Focus;

    public static bool Open() => !ForeignMods.HudOverlaysYielded && NotSuppressed() && HudUp();

    public static bool NotSuppressed() =>
        !Focus && !Application.isBatchMode && !DynamicMap.mapMaximized && !GameplayUI.GameIsPaused && !PlayerSettings.cinematicMode;

    private static bool HudUp()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        return hud != null && hud.iconLayer != null && hud.iconLayer.gameObject.activeInHierarchy;
    }
}
