using System;

namespace BoscaliSummer.Core.Effects.Immersion;

// The game's clips hold a pilot's arms out and forward, as if still on the controls; standing, they hang by the trunk. No Unity types
// so the offline runner can cover it.
internal static class PilotStance
{
    internal const float Splay = 8f, Reach = 15f;    // degrees out from the trunk, and ahead of it when not running
    internal const float Wrist = 10f;                // degrees a hand bends from the forearm's line; the game's standing clip has 35
    private const float Degrees = MathF.PI / 180f;

    // A limb's direction in the body's frame, kept within splay out to the side and reach ahead of straight down, at its own length.
    // What already hangs closer stays, so doing it twice changes nothing.
    internal static (float Out, float Down, float Ahead) Hang(float outward, float down, float ahead, float splay, float reach)
    {
        float length = MathF.Sqrt(outward * outward + down * down + ahead * ahead);
        float most = length * MathF.Sin(splay * Degrees);
        if (outward > most)
        {
            float rest = MathF.Sqrt(length * length - most * most), was = MathF.Sqrt(down * down + ahead * ahead);
            outward = most;
            if (was > 0f) { down *= rest / was; ahead *= rest / was; }
            else down = rest;
        }
        float limit = reach * Degrees;
        if (MathF.Atan2(ahead, down) > limit)
        {
            float flat = MathF.Sqrt(down * down + ahead * ahead);
            ahead = flat * MathF.Sin(limit);
            down = flat * MathF.Cos(limit);
        }
        return (outward, down, ahead);
    }
}
