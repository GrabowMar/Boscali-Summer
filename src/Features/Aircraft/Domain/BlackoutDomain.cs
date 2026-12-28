using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Pure rules of the CBU-94 Blackout glide bomb: when it opens, who is inside its graphite cloud, and how strongly the
/// cloud jams radars and drains electrical power as it ages.
/// </summary>
internal static class BlackoutRules
{
    public const string Name = "CBU-94 Blackout";
    public const string ShortName = "CBU-94";
    public const string Description =
        "Stand-off stealth carbon-filament glide dispenser. Opens 300 m above the target to rain a 350 m conductive graphite cloud that shorts hostile SAM radars, fire controls, lasers, and power supplies for 30 s with zero structural damage.";

    public const float Mass = 380f;
    public const float Price = 1.4f;
    public const float CruiseSpeed = 230f;
    public const float GLimit = 6f;
    public const float TurnRate = 18f;
    public const float FinArea = 2.2f;
    public const float RadarSize = 0.08f;
    public const float Lifetime = 180f;
    public const float MinSafeAge = 1.5f;

    // Airburst canister opening parameters.
    public const float OpenAltitudeAgl = 300f;
    public const float OpenHorizontalRange = 220f;
    public const float MaxOpenAltitudeAgl = 480f;

    // Conductive carbon-filament cloud parameters (zero structural damage).
    public const float CloudRadius = 350f;
    public const float CloudCeilingAbove = 80f;
    public const float CloudFloorBelow = 450f;
    public const float CloudDurationSeconds = 35f;
    public const float JamDurationSeconds = 30f;
    public const float JamTickInterval = 0.5f;
    public const float JamAmountPerTick = 0.85f;
    public const float PowerDrainPerSecond = 90f;
    public const float RampInSeconds = 2f;
    public const float BlastYield = 0f;
    public const float PierceDamage = 0f;

    public static float Throttle(float speed) =>
        Mathf.Clamp01(0.45f + (CruiseSpeed - speed) / 60f);

    public static bool ShouldOpen(float age, float agl, float horizontalDistToAim)
    {
        if (age < MinSafeAge) return false;
        if (horizontalDistToAim <= OpenHorizontalRange && agl <= MaxOpenAltitudeAgl) return true;
        return agl <= OpenAltitudeAgl && horizontalDistToAim <= OpenHorizontalRange * 3.5f;
    }

    public static bool InCloud(Vector3 cloudPos, Vector3 unitPos)
    {
        float dx = unitPos.x - cloudPos.x;
        float dz = unitPos.z - cloudPos.z;
        if (dx * dx + dz * dz > CloudRadius * CloudRadius) return false;
        float dy = unitPos.y - cloudPos.y;
        return dy <= CloudCeilingAbove && dy >= -CloudFloorBelow;
    }

    // Ramps 0->1 over first 2 s, holds full strength across the 30 s jam window, then tapers out by 35 s.
    public static float FilamentStrength(float cloudAge)
    {
        if (cloudAge < 0f || cloudAge >= CloudDurationSeconds) return 0f;
        if (cloudAge < RampInSeconds) return Mathf.Clamp01(cloudAge / RampInSeconds);
        if (cloudAge <= JamDurationSeconds) return 1f;
        float tail = CloudDurationSeconds - JamDurationSeconds;
        return tail > 1e-3f ? Mathf.Clamp01(1f - (cloudAge - JamDurationSeconds) / tail) : 0f;
    }

    public static bool AffectsUnit(bool isHostile, bool isMissile) => isHostile && !isMissile;
}
