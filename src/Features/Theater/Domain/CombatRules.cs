using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Theater.Domain;

internal enum Reporter { Networked, Missile, Eyes }
internal enum Fault { None, DudFuse, SeekerFail }
internal enum MoverClass { Static, Ground, Ship, Air }
internal enum SeekerKind { None, Radar, Ir, Optical, Laser, AntiRadiation, Shell }

internal static class Seeded
{
    public static float Roll01(uint a, uint b, uint salt) => (Hash(a, b, salt) >> 8) * (1f / 16777216f);

    public static float Range(uint a, uint b, uint salt, float min, float max) => min + (max - min) * Roll01(a, b, salt);

    internal static uint Hash(uint a, uint b, uint c)
    {
        unchecked
        {
            uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u ^ (c + 0x165667B1u) * 0xC2B2AE3Du;
            h ^= h >> 16; h *= 0x85EBCA6Bu;
            h ^= h >> 13; h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }
    }
}

internal static class LinkRules
{
    public static bool Shares(Reporter reporter, float distanceM, float closeRangeM, float chance, float roll01) =>
        reporter == Reporter.Networked ||
        (reporter == Reporter.Eyes && (distanceM < closeRangeM || roll01 < chance));
}

internal static class MissileFaults
{
    private const uint Salt = 0xFA17u;

    public static Fault Roll(uint missileId, float failChance, bool fusable = true)
    {
        float r = Seeded.Roll01(missileId, Salt, 1);
        if (r >= failChance) return Fault.None;
        return fusable && r < failChance * 0.5f ? Fault.DudFuse : Fault.SeekerFail;
    }

    public static float FailDelay(uint missileId) => Seeded.Range(missileId, Salt, 2, 1f, 4f);

    public static float FailRadius(float secondsSinceFail) => System.Math.Clamp(15f * secondsSinceFail, 0f, 400f);
}

/// <summary>
/// Pure maths for old radar contacts: how far an unreported unit drifts from its true place on the map, in which direction,
/// and when the track expires.
/// </summary>
internal static class TrackFog
{
    public const float LiveSeconds = 4f;
    private const float TwoPi = (float)(System.Math.PI * 2.0);

    public static float StaleAge(float secondsSinceReport) => System.Math.Max(0f, secondsSinceReport - LiveSeconds);

    public static float Radius(MoverClass c, float ageSeconds, float scale)
    {
        if (c == MoverClass.Static || ageSeconds <= 0f || scale <= 0f) return 0f;
        float rate = c == MoverClass.Air ? 30f : c == MoverClass.Ship ? 5f : 3f;
        float cap = c == MoverClass.Air ? 1000f : 600f;
        return System.Math.Min(cap, rate * ageSeconds * scale);
    }

    public static Vec3 Drift(uint id, float reportTime, float now, float radius, bool surface)
    {
        if (radius <= 0f) return Vec3.Zero;
        uint seed = Seeded.Hash(id, (uint)System.Math.Round(reportTime * 10f), 0xF06u);
        float t = now - reportTime;
        float w1 = Omega(seed, 1), w2 = Omega(seed, 2), w3 = Omega(seed, 3);
        float angle = Seeded.Roll01(seed, 0, 4) * TwoPi
            + 0.8f * (float)System.Math.Sin(w1 * t + Phase(seed, 5))
            + 0.4f * (float)System.Math.Sin(w2 * t + Phase(seed, 6));
        float length = radius * (0.6f + 0.4f * (float)System.Math.Sin(w3 * t + Phase(seed, 7)));
        if (surface) return new Vec3((float)System.Math.Cos(angle) * length, 0f, (float)System.Math.Sin(angle) * length);
        float h = length * 0.95f;
        return new Vec3(
            (float)System.Math.Cos(angle) * h,
            length * 0.3f * (float)System.Math.Sin(w2 * t + Phase(seed, 8)),
            (float)System.Math.Sin(angle) * h);
    }

    public static bool Expired(MoverClass c, float ageSeconds, float expirySeconds, bool engaged)
    {
        if (c == MoverClass.Static || expirySeconds <= 0f || engaged) return false;
        return ageSeconds > (c == MoverClass.Air ? expirySeconds / 3f : expirySeconds);
    }

    private static float Omega(uint seed, uint salt) => TwoPi / Seeded.Range(seed, salt, 1, 90f, 150f);
    private static float Phase(uint seed, uint salt) => Seeded.Roll01(seed, salt, 2) * TwoPi;
}

internal static class Triggers
{
    public const float CloudMaxRadius = 25f, CloudGrowSeconds = 3f, CloudHoldUntil = 25f, CloudGoneAt = 28f;

    public static bool SmokeEligible(SeekerKind kind, bool armoured, int chargesLeft) =>
        armoured && chargesLeft > 0 && (kind == SeekerKind.Laser || kind == SeekerKind.Ir || kind == SeekerKind.Optical);

    public static bool Reacts(uint missileId, uint targetId, float chance) => Seeded.Roll01(missileId, targetId, 0x5307u) < chance;

    public static float ReactDelay(uint missileId, uint targetId) => Seeded.Range(missileId, targetId, 0x5308u, 0.6f, 1.8f);

    public static float CloudRadius(float age)
    {
        if (age <= 0f || age >= CloudGoneAt) return 0f;
        if (age < CloudGrowSeconds) return CloudMaxRadius * age / CloudGrowSeconds;
        if (age <= CloudHoldUntil) return CloudMaxRadius;
        return CloudMaxRadius * (CloudGoneAt - age) / (CloudGoneAt - CloudHoldUntil);
    }

    public static bool SegmentHitsSphere(Vec3 a, Vec3 b, Vec3 centre, float radius)
    {
        if (radius <= 0f) return false;
        Vec3 ab = b - a;
        float len2 = ab.SqrLength;
        float t = len2 > 1e-6f ? System.Math.Clamp(Vec3.Dot(centre - a, ab) / len2, 0f, 1f) : 0f;
        return (centre - (a + ab * t)).SqrLength <= radius * radius;
    }

    public static bool DecoyEligible(SeekerKind kind) =>
        kind == SeekerKind.Radar || kind == SeekerKind.Ir || kind == SeekerKind.Optical || kind == SeekerKind.Laser;

    public static float DecoyChance(SeekerKind kind) =>
        kind == SeekerKind.Radar ? 0.4f : DecoyEligible(kind) ? 0.25f : 0f;

    public static bool EmconReacts(uint missileId, uint radarUnitId, float chance) => Seeded.Roll01(missileId, radarUnitId, 0xE3C0u) < chance;

    public static float EmconDelay(uint missileId, uint radarUnitId) => Seeded.Range(missileId, radarUnitId, 0xE3C1u, 1f, 4f);
}
