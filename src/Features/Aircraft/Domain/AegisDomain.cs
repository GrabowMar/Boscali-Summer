using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class AegisEnvelope
{
    public const float DropClearSeconds = .12f;
    public const float SlewEnd = .40f;
    public const float ArmSeconds = .42f;

    public const float ProximityRadius = 40f;

    public static bool Contact(Vector3 previous, Vector3 current, float radius)
    {
        Vector3 step=current-previous;
        float t=step.sqrMagnitude < 1e-8f ? 0f : Mathf.Clamp01(-Vector3.Dot(previous,step)/step.sqrMagnitude);
        return (previous+step*t).sqrMagnitude <= radius*radius;
    }
}

internal struct AegisThreat
{
    public Vector3 RelativePosition;
    public Vector3 RelativeVelocity;
    public Vector3 MissileVelocity;
    public bool TrackingHost;
    public bool EnemyFaction;
    public bool AlreadyEngaged;
}

internal static class AegisIntercept
{
    public const string DisplayName = "AEGIS";
    public const float MaxRange = 6000f;
    public const float FireCooldown = 0.5f;
    public const float HeldGap = 0.15f;
    public const float NoticeCooldown = 1.5f;
    public const float MinUnguidedClosing = 50f;
    public const float MaxUnguidedAngle = 15f;
    public const float MinKillDamage = 500f;
    public const float DefenceLifetime = 8f;

    public static bool IsHeadingAtHost(in AegisThreat threat, out float distance)
    {
        distance = threat.RelativePosition.magnitude;
        if (distance < 1f || distance > MaxRange) return false;
        Vector3 dirToMissile = threat.RelativePosition / distance;
        float closing = -Vector3.Dot(dirToMissile, threat.RelativeVelocity);
        if (threat.TrackingHost) return closing > 0f;
        if (!threat.EnemyFaction || closing < MinUnguidedClosing) return false;
        float speedSq = threat.MissileVelocity.sqrMagnitude;
        if (speedSq < 1f) return false;
        float angle = Vector3.Angle(threat.MissileVelocity, -dirToMissile);
        return angle <= MaxUnguidedAngle;
    }

    public static int PickClosest(AegisThreat[] candidates, int count, bool allowEngagedFallback)
    {
        int bestFree = -1;
        float bestFreeDist = float.MaxValue;
        int bestEngaged = -1;
        float bestEngagedDist = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            if (!IsHeadingAtHost(in candidates[i], out float dist)) continue;
            if (!candidates[i].AlreadyEngaged)
            {
                if (dist < bestFreeDist) { bestFreeDist = dist; bestFree = i; }
            }
            else if (allowEngagedFallback && dist < bestEngagedDist)
            {
                bestEngagedDist = dist;
                bestEngaged = i;
            }
        }
        return bestFree >= 0 ? bestFree : bestEngaged;
    }

    public static bool IsHeld(float now, float lastSeen) => lastSeen >= 0f && now - lastSeen < HeldGap;
}

internal enum SnapVerdict { Fire, Busy, Empty, NoTarget, NotAir, OutOfRange, OffNose }

/// <summary>
/// Rules for an AEGIS dart fired at an aircraft instead of an incoming missile: range and off-nose limits, hit radius and
/// damage, plus the launcher door and fin motion of the darts.
/// </summary>
internal static class AegisSnap
{
    public const float MaxRange = 2500f;
    public const float MaxOffNose = 70f;
    public const float Lifetime = 8f;
    public const float DefenceLifetime = 6f;
    public const float DamageScale = 2f;
    public const float HeldGap = .15f;

    public const float DoorLead = .15f;
    public const float DoorHold = .6f;
    public const float DoorClose = .3f;
    public const float DoorAngle = 100f;

    public const float FinStart = .05f;
    public const float FinEnd = .2f;

    public const float RangeSlack = 1.2f;
    public const float AngleSlack = 10f;

    public static bool ServerAccepts(float range, float offNoseDeg) =>
        range <= MaxRange * RangeSlack && offNoseDeg <= MaxOffNose + AngleSlack;

    public static SnapVerdict Judge(bool hasTarget, bool air, float range, float offNoseDeg, int ammo)
    {
        if (ammo <= 0) return SnapVerdict.Empty;
        if (!hasTarget) return SnapVerdict.NoTarget;
        if (!air) return SnapVerdict.NotAir;
        if (range > MaxRange) return SnapVerdict.OutOfRange;
        if (offNoseDeg > MaxOffNose) return SnapVerdict.OffNose;
        return SnapVerdict.Fire;
    }

    public static string Reason(SnapVerdict verdict, float range)
    {
        switch (verdict)
        {
            case SnapVerdict.Empty: return "NO DARTS LEFT";
            case SnapVerdict.NoTarget: return "NO LOCKED TARGET";
            case SnapVerdict.NotAir: return "AIR TARGETS ONLY";
            case SnapVerdict.OutOfRange: return "RANGE " + Km(range) + " km > 2.5";
            case SnapVerdict.OffNose: return "TARGET OFF THE NOSE";
            default: return null;
        }
    }

    public static string Km(float metres) => (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture);

    public static float Damage(float pierce, float closing, float scale) => pierce * Mathf.Clamp(closing / 300f, 1f, 4f) * scale;

    public static float ContactRadius(float maxRadius) => Mathf.Clamp(maxRadius, 2f, 15f);

    public static bool Contact(Vector3 previous, Vector3 current, Vector3 closingVelocity, float dt, float radius) =>
        AegisEnvelope.Contact(previous, current, radius) ||
        AegisEnvelope.Contact(current, current + closingVelocity * (dt * 1.1f), radius);

    public static float Door(float sinceTrigger) => sinceTrigger < DoorHold
        ? Mathf.SmoothStep(0f, 1f, sinceTrigger / DoorLead)
        : 1f - Mathf.SmoothStep(0f, 1f, (sinceTrigger - DoorHold) / DoorClose);

    public static float DoorSwing(float lateral) => lateral >= 0f ? -DoorAngle : DoorAngle;

    public static float Fins(float age) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FinStart, FinEnd, age));

    public static float FinSwing(Vector3 tip, Vector3 fromAxis, Vector3 bodyForward, out Vector3 axis)
    {
        axis = Vector3.zero;
        Vector3 radial = Vector3.ProjectOnPlane(fromAxis, bodyForward);
        if (radial.sqrMagnitude < 1e-8f || tip.sqrMagnitude < 1e-8f) return 0f;
        Vector3 cross = Vector3.Cross(tip, radial);
        if (cross.sqrMagnitude < 1e-10f) return 0f;
        axis = cross.normalized;
        return Vector3.Angle(tip, radial);
    }
}
