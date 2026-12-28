namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum AudioPlayDecision : byte
{
    Block = 0,
    Allow = 1,
    AllowIfMissile = 2,
}

/// <summary>
/// Rules for muting distant sounds to save performance: which far 3D sounds may start, the cull and wake distances of unit
/// loops, and which loops resume without a gun firing forever.
/// </summary>
internal static class AudioCullingRules
{
    public const float GroundCullDistM = 1500f;
    public const float GroundWakeDistM = 1250f;
    public const float AirCullDistM = 2500f;
    public const float AirWakeDistM = 2100f;
    public const float SpatialGuardDistM = 1500f;
    public const float SpatialGuardDistSq = SpatialGuardDistM * SpatialGuardDistM;
    public const float MaxDistSlack = 1.15f;

    public static AudioPlayDecision EvaluateSpatialPlay(
        bool enabled,
        bool exemptGameState,
        float spatialBlend,
        bool hasCamera,
        bool isLoop,
        float distSq,
        float maxDistance)
    {
        if (!enabled) return AudioPlayDecision.Block;
        if (exemptGameState) return AudioPlayDecision.Allow;
        if (spatialBlend < 0.25f) return AudioPlayDecision.Allow;

        // Active 3D loops must never be vetoed on Play(): DistantAudioCuller manages unit loop enabled state
        // directly (and wakes aircraft at 2100 m > 1500 m), while missile flight/motor loops and long-range
        // weapon loops (FiresRodDescent, FirefightAudio, custom missile mods) call Play() once at ignition.
        if (isLoop) return AudioPlayDecision.Allow;
        if (!hasCamera) return AudioPlayDecision.Allow;
        if (distSq <= SpatialGuardDistSq) return AudioPlayDecision.Allow;

        if (maxDistance > 0f)
        {
            float reach = maxDistance * MaxDistSlack;
            if (distSq <= reach * reach) return AudioPlayDecision.Allow;
        }

        // Beyond audible range for stationary non-looping gunfire/impacts, but fast-moving missiles use
        // multi-second non-looping booster burns (e.g. ASHM_Booster, solid rocket motors) that close km in seconds.
        return AudioPlayDecision.AllowIfMissile;
    }

    // A culled loop comes back only if it was running (or starts itself); a gun's firing loop is stopped by the gun's
    // own FixedUpdate, which is off once the gun idles, so restarting it plays "firing" forever.
    public static bool ResumeOnWake(bool wasPlaying, bool playOnAwake, bool isWeapon) =>
        !isWeapon && (wasPlaying || playOnAwake);
}
