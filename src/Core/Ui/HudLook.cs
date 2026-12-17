namespace BoscaliSummer.Core.Ui;

/// <summary>The HUD look. Since the game 0.35 port there is one: the mod's visor HUD around the game's own centre (Vanilla+ was removed).</summary>
internal static class HudLooks
{
    // shortcut: the old Vanilla+ branches still test Default (always true); collapse them file by file when next touched.
    public static bool Default => true;

    // Token caches compare this to rebuild after a look change; there is one look now.
    public const int Version = 1;

    // Style-following buffers read the glow before the board applies it, so the first reader sets it here.
    static HudLooks() => Apply();

    public static void Apply()
    {
        Pure.AvQuadBuffer.StyleGlow = HudGlow.Stroke;
        Pure.AvQuadBuffer.StyleGlowAlpha = HudGlow.Alpha;
    }
}
