using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Fire;

/// <summary>
/// Pure seeded rules for ammunition cook-off of a destroyed ground vehicle: how many delayed follow-ups come and how many
/// seconds apart, each able to set a nearby building or forest on fire.
/// </summary>
internal static class CookoffPolicy
{
    public const int MaxScheduled = 8;
    public const float MinDelay = 2f;
    public const float MaxDelay = 8f;

    public static uint Hash(int instanceId, int x25, int z25) =>
        Deterministic.Hash(instanceId, x25, z25, unchecked((int)0xC00FF01u));

    public static int FollowUps(uint hash)
    {
        float u = Deterministic.UnitFloat(hash);
        if (u < 0.35f) return 0;
        if (u < 0.8f) return 1;
        return 2;
    }

    public static float DelaySeconds(uint hash, int generation)
    {
        float u = Deterministic.UnitFloat(hash ^ ((uint)generation * 0x9E3779B9u));
        return MinDelay + u * (MaxDelay - MinDelay);
    }

    public static float DueAt(float born, uint hash, int generation)
    {
        float t = born;
        for (int g = 1; g <= generation; g++)
            t += DelaySeconds(hash, g);
        return t;
    }
}

internal static class FireGroundSnapPolicy
{
    internal const float SeaMargin = 1f;

    internal static bool CanAnchor(float hitY, float requestY, float seaLevel, float maxDrop)
    {
        if (hitY <= seaLevel + SeaMargin) return false;
        float delta = hitY - requestY;
        return delta <= maxDrop && delta >= -maxDrop;
    }
}

internal static class ForestSpreadPolicy
{
    internal const float EdgeSampleRadius = 12f;
    internal const float CrossingSampleRadius = 14f;

    internal static bool HasCrossingFuel(ForestIndex index, FireFrontCell cell, int edge)
    {
        FireFrontCell.Point a = cell.Vertices[edge];
        FireFrontCell.Point b = cell.Vertices[(edge + 1) % cell.Count];
        FireFrontCell.Point other = FireFrontCell.Seed(
            (int)(cell.Neighbours[edge] >> 32), (int)cell.Neighbours[edge]);
        float midX = cell.Center.X + (a.X + b.X) * 0.5f;
        float midZ = cell.Center.Z + (a.Z + b.Z) * 0.5f;

        bool edgeFuel = false;
        for (int sample = 1; sample <= 3 && !edgeFuel; sample++)
        {
            float t = sample * 0.25f;
            edgeFuel = index.ContainsWithin(
                cell.Center.X + a.X + (b.X - a.X) * t,
                cell.Center.Z + a.Z + (b.Z - a.Z) * t,
                EdgeSampleRadius);
        }
        if (!edgeFuel) return false;

        if (!index.ContainsWithin((midX + other.X) * 0.5f, (midZ + other.Z) * 0.5f,
                CrossingSampleRadius))
            return false;
        return index.Contains(other.X, other.Z);
    }
}

internal static class FireScorchPolicy
{
    internal const float TreeClearBlastBaseRadius = 0.72f;
    internal const float BurnMarkBaseRadius = 260f;
    internal const float ScarBaseDiameter = 45f;

    internal static float TreeClearBlastRadius(float clusterScale) =>
        TreeClearBlastBaseRadius * ClusterGrowth(clusterScale);

    internal static float BurnMarkRadius(float clusterScale) =>
        BurnMarkBaseRadius * ClusterGrowth(clusterScale);

    internal static float ScarDiameter(float clusterScale) =>
        ScarBaseDiameter * ClusterGrowth(clusterScale);

    private static float ClusterGrowth(float clusterScale) =>
        0.85f + 0.15f * Scalar.Clamp(clusterScale, 1f, 3f);
}

internal static class CloudDeckPolicy
{
    internal const int BehindDeckQueue = 2957;

    internal static bool IsBehindDeck(float cameraY, float plumeY, float deckY)
    {
        return (cameraY > deckY) != (plumeY > deckY);
    }
}
