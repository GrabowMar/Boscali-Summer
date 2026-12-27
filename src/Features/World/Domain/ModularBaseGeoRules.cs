using System;

namespace BoscaliSummer.Features.World.Domain;

internal static class ModularBaseGeoRules
{
    public const float SeaMinDepthM = 16f;
    public const float SeaMaxDepthM = 220f;
    public const float FlatMaxSlopeDeg = 10f;
    public const float MountainMaxSlopeDeg = 45f;

    public static float GroundElevation(BaseGeography geo, float terrainY, float seaY) =>
        geo == BaseGeography.Sea ? seaY : terrainY;

    public static float MaxPierDepth(BaseGeography geo) => geo switch
    {
        BaseGeography.Sea => 22f,
        BaseGeography.Flat => 6f,
        BaseGeography.Mountain => 48f,
        _ => 22f,
    };

    public static float MaxSlopeDeg(BaseGeography geo) => geo switch
    {
        BaseGeography.Sea => 0f,
        BaseGeography.Flat => FlatMaxSlopeDeg,
        BaseGeography.Mountain => MountainMaxSlopeDeg,
        _ => 0f,
    };

    public static bool ValidateSkirtGrounding(
        BaseGeography geo,
        float slopeDeg,
        float footprintRadius,
        float waterDepth)
    {
        if (!float.IsFinite(slopeDeg) || !float.IsFinite(footprintRadius) || !float.IsFinite(waterDepth))
            return false;
        if (footprintRadius <= 0f || slopeDeg < 0f) return false;

        switch (geo)
        {
            case BaseGeography.Sea:
                return waterDepth >= SeaMinDepthM && waterDepth <= SeaMaxDepthM;
            case BaseGeography.Flat:
                if (slopeDeg > FlatMaxSlopeDeg) return false;
                float flatDrop = footprintRadius * MathF.Tan(slopeDeg * (MathF.PI / 180f));
                return flatDrop <= MaxPierDepth(BaseGeography.Flat) + 7.5f;
            case BaseGeography.Mountain:
                if (slopeDeg > MountainMaxSlopeDeg) return false;
                // Pier drop checks effective outer crown reach (~0.75 * footprint radius on stepped terraces).
                float mtnDrop = footprintRadius * 0.75f * MathF.Tan(slopeDeg * (MathF.PI / 180f));
                return mtnDrop <= MaxPierDepth(BaseGeography.Mountain) + 12f;
            default:
                return false;
        }
    }

    public static float SlowdownContribution(
        float tierSlowdown,
        float slowdownRadiusM,
        float footprintRadiusM,
        float integrity01,
        bool coreAlive,
        float distanceM)
    {
        if (!float.IsFinite(distanceM) || distanceM < 0f) return 0f;
        if (tierSlowdown <= 0f || slowdownRadiusM <= 0f || distanceM >= slowdownRadiusM) return 0f;
        float integrity = Math.Clamp(integrity01, 0f, 1f);
        if (integrity <= 0f) return 0f;

        float coreMult = coreAlive ? 1.0f : 0.50f;
        float inner = Math.Max(0f, footprintRadiusM);
        float falloff = distanceM <= inner
            ? 1f
            : 1f - (distanceM - inner) / Math.Max(1f, slowdownRadiusM - inner);
        return Math.Clamp(tierSlowdown * coreMult * falloff * (0.4f + 0.6f * integrity), 0f, 1f);
    }

    public static float CombineSlowdowns(float existing, float added)
    {
        float a = Math.Clamp(existing, 0f, 1f);
        float b = Math.Clamp(added, 0f, 1f);
        return 1f - (1f - a) * (1f - b);
    }
}
