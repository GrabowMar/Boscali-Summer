using System;

namespace BoscaliSummer.Features.Mission.Domain;

/// <summary>How the two units of the Fold take damage and die.</summary>
internal static class FoldUnits
{
    /// <summary>Open, before and while it strikes, the heart lies bare and every hit counts this many times.</summary>
    public const float BareFactor = 2f;
    public const float PullSeconds = 0.55f, HushSeconds = 0.10f;
    /// <summary>Charge of the bursting heart: hurts what is within about 65 m, other Fold units included.</summary>
    public const float BurstYield = 35f;
    public const float StepSeconds = 0.26f;

    /// <summary>Rocks torn off at a share of health left. The last ones go shortly before it dies.</summary>
    public static int RocksLost(float healthLeft, int rocks) =>
        Math.Min(rocks, Math.Max(0, (int)Math.Ceiling((1f - healthLeft) * 1.25f * rocks - 0.05f)));

    /// <summary>Which rock goes next, so that they do not fall off in a row. Every rock comes up once.</summary>
    public static int RockToLose(int turn, int rocks, int seed)
    {
        int stride = 1;
        for (int s = 5; s < rocks; s++) if (Common(s, rocks) == 1) { stride = s; break; }
        return ((turn * stride + seed % rocks) % rocks + rocks) % rocks;
    }

    private static int Common(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }

    /// <summary>How far the rocks are drawn in, 0..1: a slow heave, then a snap.</summary>
    public static float Pull(float seconds)
    {
        float t = Math.Min(1f, Math.Max(0f, seconds / PullSeconds));
        return t * t * t;
    }

    /// <summary>A foot moves when it lags too far behind; the faster the walk, the longer the stride. One foot at a time, two when it runs.</summary>
    public static bool MayStep(float lag, float speed, int othersInAir) => lag > 1.6f + speed * 0.10f && othersInAir < (speed > 9f ? 2 : 1);
}
