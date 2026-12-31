namespace BoscaliSummer.Features.Wing.Domain;

/// <summary>When a vehicle a player sent somewhere goes back to the war on its own.</summary>
internal static class PlayerOrderRules
{
    public const float ArrivedMetres = 60f, StandingMps = 1f;
    public const float RestSeconds = 120f, StuckSeconds = 240f;

    /// <summary>Seconds it has now stood still; moving starts the count again.</summary>
    public static float Standing(float before, float speedMps, float stepSeconds) =>
        speedMps < StandingMps && speedMps > -StandingMps ? before + stepSeconds : 0f;

    /// <summary>Two minutes where it was sent, or four when it got stuck on the way.</summary>
    public static bool Rejoins(float standingSeconds, float metresToGo) =>
        standingSeconds >= (metresToGo <= ArrivedMetres ? RestSeconds : StuckSeconds);
}

/// <summary>Whether a vehicle under a player's control is about to drive into water deep enough to drown it.</summary>
internal static class DeepWaterRules
{
    /// <summary>The game floods a vehicle at two metres; the warning comes earlier.</summary>
    public const float WarnDepth = 1.4f;
    public const int Samples = 4;

    /// <summary>How far ahead to look, in metres: the braking distance and two seconds to react.</summary>
    public static float LookAhead(float speedMps, float halfLength)
    {
        float v = speedMps < 0f ? -speedMps : speedMps;
        return halfLength + 4f + v * 2f + v * v / 8f;
    }

    /// <summary>Distance of sample i, the last one at the full look-ahead.</summary>
    public static float SampleAt(int i, float lookAhead) => lookAhead * (i + 1) / Samples;
}
