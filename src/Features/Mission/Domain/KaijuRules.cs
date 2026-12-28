using System;

namespace BoscaliSummer.Features.Mission.Domain;

internal enum KaijuAction : byte { Rise, Walk, Idle, Roar, LaserCharge, LaserFire, Spike, SwipeL, SwipeR, Flinch, Death }

internal enum Weakspot : byte { Throat, Eye, Sac, Shoulder, Elbow, Wrist, Knee, Ankle, Tail, Heart }

internal struct KaijuDamage
{
    public bool Throat, WristL, WristR;
    public int Eyes, Sacs, Knees, Broken, Total;
    public bool HeartExposed => Broken >= KaijuRules.HeartGuard;
    public bool Raging => Total > 0 && Broken * 2 >= Total;
}

internal struct KaijuSense
{
    public float Distance;
    public float Bearing;
}

/// <summary>
/// Picks the kaiju's next attack (claw swipe, laser, spikes, roar) from range, bearing, cooldowns and destroyed weak spots,
/// and its walking speed; no game types.
/// </summary>
internal sealed class KaijuRules
{
    public const float Scale = 15f;
    public const float WalkSpeed = 40f;
    public const float TurnRate = 4f;
    public const float ClawReach = 700f;
    public const float LaserRange = 9000f;
    public const float SpikeRange = 8000f;
    public const float LaserFireSeconds = 5f;
    public const int HeartGuard = 12;

    private float nextLaser, nextSpike, nextSwipe, nextRoar;

    public KaijuRules(float startTime = 0f)
    {
        nextLaser = startTime + 8f;
        nextSpike = startTime + 4f;
        nextRoar = startTime + 30f;
        nextSwipe = startTime;
    }

    public KaijuAction Choose(float now, KaijuSense s, KaijuDamage d)
    {
        bool right = s.Bearing >= 0f;
        if (s.Distance <= ClawReach && now >= nextSwipe && (right ? d.WristR : d.WristL))
            return right ? KaijuAction.SwipeR : KaijuAction.SwipeL;
        if (d.Throat && s.Distance > ClawReach && s.Distance <= LaserRange && System.Math.Abs(s.Bearing) <= 70f && now >= nextLaser)
            return KaijuAction.LaserCharge;
        if (d.Sacs > 0 && s.Distance <= SpikeRange && now >= nextSpike) return KaijuAction.Spike;
        if (s.Distance <= SpikeRange && now >= nextRoar) return KaijuAction.Roar;
        return KaijuAction.Walk;
    }

    public void Commit(KaijuAction action, float now, KaijuDamage d)
    {
        float k = d.Raging ? 0.65f : 1f;
        switch (action)
        {
            case KaijuAction.SwipeL:
            case KaijuAction.SwipeR: nextSwipe = now + 6f * k; break;
            case KaijuAction.LaserCharge:
                nextLaser = now + 24f * k;
                nextSpike = System.Math.Max(nextSpike, now + 9f);
                break;
            case KaijuAction.Spike: nextSpike = now + 14f * k; break;
            case KaijuAction.Roar: nextRoar = now + 50f; break;
        }
    }

    public static float Speed(KaijuDamage d) => WalkSpeed * (d.Knees >= 2 ? 1f : d.Knees == 1 ? 0.7f : 0.4f);

    public static float LaserLag(KaijuDamage d) => d.Eyes >= 2 ? 0.9f : d.Eyes == 1 ? 1.4f : 2.2f;

    public const float LaserSweepRate = 25f;

    public static int SpikesPerVolley(KaijuDamage d) => d.Sacs * (d.Raging ? 2 : 1);
}
