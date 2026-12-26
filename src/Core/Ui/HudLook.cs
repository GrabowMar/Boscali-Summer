namespace BoscaliSummer.Core.Ui;

/// <summary>The HUD look: the mod's visor HUD around the game's own centre.</summary>
internal static class HudLooks
{
    public static bool Default => true;

    public const int Version = 2;

    // Style-following buffers read the glow before the board applies it, so the first reader sets it here.
    static HudLooks() => Apply();

    public static void Apply()
    {
        Pure.AvQuadBuffer.StyleGlow = HudGlow.Stroke;
        Pure.AvQuadBuffer.StyleGlowAlpha = HudGlow.Alpha;
    }
}
