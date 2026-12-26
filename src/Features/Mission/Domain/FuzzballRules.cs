using System;

namespace BoscaliSummer.Features.Mission.Domain;

/// <summary>Numbers and pure rules of Fuzzball's arcade play: even sides, getting the next plane, the arena.</summary>
internal static class FuzzballRules
{
    public const int PerTeam = 6;
    public const float RespawnSeconds = 2f;
    public const float GroundedSeconds = 8f;
    public const float OutsideSeconds = 10f;
    public const float ArenaRadiusM = 20000f;
    public const int IntermissionSeconds = 15;
    public const float TakeoverMinAltitudeM = 400f;
    public const float TakeoverMinEnemyM = 2500f;
    public const float TakeoverDiveLimit = -0.35f;   // nose direction, straight down is -1
    public const float SwapClearM = 4000f;
    public const float LowFuel = 0.2f;

    /// <summary>Planes per side: six, or as many as the bigger side has humans.</summary>
    public static int Target(int humans0, int humans1) => System.Math.Max(PerTeam, System.Math.Max(humans0, humans1));

    /// <summary>How good a bot is to put a pilot in: the smallest wins (closest to the fight), negative is not safe to take.</summary>
    public static float TakeoverCost(float altitudeM, float noseY, bool missileInbound, float nearestEnemyM) =>
        altitudeM < TakeoverMinAltitudeM || noseY < TakeoverDiveLimit || missileInbound || nearestEnemyM < TakeoverMinEnemyM
            ? -1f : nearestEnemyM;
}

/// <summary>Watches one human pilot's plane and says when it is time for the next one.</summary>
internal sealed class PlaneWatch
{
    private float lost = -1f, grounded = -1f, outside = -1f;   // when it began; -1 is not now

    /// <summary>True once the pilot has waited long enough without a flying plane, parked, or outside the arena.</summary>
    public bool Step(float now, bool gone, bool onGround, bool outsideArena)
    {
        if (gone)
        {
            grounded = outside = -1f;
            if (lost < 0f) lost = now;
            return now - lost >= FuzzballRules.RespawnSeconds;
        }
        lost = -1f;
        grounded = !onGround ? -1f : grounded < 0f ? now : grounded;
        outside = !outsideArena ? -1f : outside < 0f ? now : outside;
        return grounded >= 0f && now - grounded >= FuzzballRules.GroundedSeconds ||
            outside >= 0f && now - outside >= FuzzballRules.OutsideSeconds;
    }

    public void Reset() => lost = grounded = outside = -1f;
}
