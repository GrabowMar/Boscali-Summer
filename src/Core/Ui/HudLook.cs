namespace BoscaliSummer.Core.Ui;

/// <summary>The player's HUD style: the cyan visor HUD with the full board (Default), or the game's own HUD with plated additions (Vanilla+).</summary>
internal enum HudLook : byte { Default, VanillaPlus }

/// <summary>The live HUD style. Settings set it once a frame; token caches compare Version to rebuild after a switch.</summary>
internal static class HudLooks
{
    public static HudLook Current { get; private set; }

    // Starts at 1 so caches that start at 0 build for the starting look.
    public static int Version { get; private set; } = 1;

    public static bool Default => Current == HudLook.Default;

    // Style-following buffers read the glow before the first Set, so the starting look sets it here.
    static HudLooks() => ApplyGlow();

    public static void Set(HudLook look)
    {
        if ((uint)look > (uint)HudLook.VanillaPlus) look = HudLook.Default;
        if (look == Current) return;
        Current = look;
        Version++;
        ApplyGlow();
    }

    private static void ApplyGlow()
    {
        Pure.AvQuadBuffer.StyleGlow = HudGlow.Stroke;
        Pure.AvQuadBuffer.StyleGlowAlpha = HudGlow.Alpha;
    }
}
