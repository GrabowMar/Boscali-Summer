namespace BoscaliSummer.Core.Ui.Pure;

internal enum HudSpan { Full, Cinema, Standard }

/// <summary>
/// Pure maths that moves HUD instruments inwards on ultrawide screens to a 21:9 or 16:9 span, and fades navigation markers
/// near the centre of view.
/// </summary>
internal static class HudFraming
{
    // All coordinates are in the caller's canvas units. The camera, native map and
    // projections always keep the full viewport, only the instrument columns move.
    internal static float Inset(float width, float height, HudSpan span)
    {
        if (span == HudSpan.Full || !(height > 0) || !(width > 0) ||
            !float.IsFinite(width) || !float.IsFinite(height)) return 0f;
        float limit = span == HudSpan.Cinema ? 21f : 16f;
        return System.Math.Max(0f, (width - height * (limit / 9f)) * .5f);
    }

    // Center-relative distances in the visor's 1080-unit reference frame.
    internal static float NavigationOpacity(float x, float y)
    {
        float gap = System.Math.Max(System.Math.Abs(x) - 62f, System.Math.Abs(y) - 24f);
        float t = System.Math.Clamp(gap / 74f, 0f, 1f);
        return .32f + .68f * t * t * (3f - 2f * t);
    }
}
