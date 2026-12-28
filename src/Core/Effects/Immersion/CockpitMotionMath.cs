using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Pure formulas for cockpit feel: head lean under G, spring motion, comfort limits on shake, speed of sound, Mach buffet,
/// wind rush and airframe creak volume.
/// </summary>
internal static class ImmersionMath
{
    public const float MaxPitchDeg = 12f;
    public const float MaxYawDeg = 15f;
    public const float MaxRollDeg = 10f;

    private const float HeadOmega = 22f;
    private const float HeadDamping = 0.85f;

    public static (float pitch, float yaw, float roll) ComposeMotion(float pitch, float yaw,
        float roll, float strength, bool comfort)
    {
        if (strength <= 0f || float.IsNaN(strength) || float.IsInfinity(strength)) return (0f, 0f, 0f);
        float ceiling = System.Math.Min(strength, 2f);
        float scale = comfort ? 0.25f : 1f;
        return (FiniteClamp(pitch, 2f * ceiling) * scale,
            FiniteClamp(yaw, 1.2f * ceiling) * scale, FiniteClamp(roll, 2f * ceiling) * scale);
    }

    private static float FiniteClamp(float value, float limit) =>
        float.IsNaN(value) || float.IsInfinity(value) ? 0f : Scalar.Clamp(value, -limit, limit);

    public static (float pitch, float yaw, float roll) HeadTarget(
        float forceX, float forceY, float forceZ,
        float rollRateDeg, float yawRateDeg, float strength)
    {
        if (strength <= 0f) return (0f, 0f, 0f);
        float load = forceY - 1f;

        float pitch = System.Math.Sign(load) * 1.6f * (float)System.Math.Log(1f + System.Math.Abs(load)) - forceZ * 0.8f;
        float roll = -forceX * 3.5f + Scalar.Clamp(rollRateDeg / 90f, -1f, 1f) * 0.8f;
        float yaw = Scalar.Clamp(yawRateDeg / 20f, -1f, 1f) * 1.5f + Scalar.Clamp(rollRateDeg / 180f, -1f, 1f) * 0.6f;
        return (Scalar.Clamp(pitch * strength, -MaxPitchDeg, MaxPitchDeg),
                Scalar.Clamp(yaw * strength, -MaxYawDeg, MaxYawDeg),
                Scalar.Clamp(roll * strength, -MaxRollDeg, MaxRollDeg));
    }

    public static (float position, float velocity) SpringStep(float position, float velocity, float target, float dt)
    {
        if (dt <= 0f) return (position, velocity);
        float k = HeadOmega * HeadOmega;
        float c = 2f * HeadDamping * HeadOmega;
        int steps = System.Math.Max(1, (int)System.Math.Ceiling(dt / 0.01f));
        float h = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            velocity += (k * (target - position) - c * velocity) * h;
            position += velocity * h;
        }
        return (position, velocity);
    }

    public static float SpeedOfSound(float altitudeM)
    {
        float tempC = 15f - 0.0065f * System.Math.Max(0f, altitudeM);
        float tempK = System.Math.Max(180f, tempC + 273.15f);
        return (float)(20.05 * System.Math.Sqrt(tempK));
    }

    public static float MachBuffet(float machNumber, float strength)
    {
        if (strength <= 0f) return 0f;
        float dist = System.Math.Abs(machNumber - 0.98f);
        if (dist >= 0.12f) return 0f;
        float norm = 1f - dist / 0.12f;
        float intensity = norm * norm * 0.28f * strength;
        return Scalar.Clamp(intensity, 0f, 0.5f);
    }

    public static (float volume, float pitch) WindRush(float airspeedMps, float gLoad, float strength)
    {
        if (strength <= 0f || airspeedMps < 40f) return (0f, 1f);
        float speedNorm = Scalar.Clamp((airspeedMps - 40f) / 280f, 0f, 1f);
        float gNorm = Scalar.Clamp(gLoad / 8f, 0f, 0.4f);
        float volume = Scalar.Clamp((speedNorm * 0.72f + gNorm * 0.28f) * strength, 0f, 0.85f);
        float pitch = 0.85f + speedNorm * 0.5f + gNorm * 0.2f;
        return (volume, pitch);
    }

    public static float CreakVolume(float jerkGPerSec, float thresholdGPerSec = 2.5f)
    {
        if (jerkGPerSec < thresholdGPerSec) return 0f;
        return Scalar.Clamp((jerkGPerSec - thresholdGPerSec) / 20f, 0.15f, 0.5f);
    }
}

/// <summary>
/// Pure state of the camera jolts: how gun recoil, landing bump, sonic bump and gear lock clunk build up and fade, and when
/// the sound barrier or a gear lock counts.
/// </summary>
internal sealed class MotionEnvelope
{
    private bool machPrimed;
    private bool machArmed;
    private int outsideSide;
    private float lastCrossing = -100f;
    private bool gearPrimed, gearMoving;
    private int gearDirection;
    public float Recoil { get; private set; }
    public float Landing { get; private set; }
    public float Sonic { get; private set; }
    public float GearLock { get; private set; }

    public void AddGun(float momentum, float strength)
    {
        if (strength <= 0f || momentum <= 0f) return;
        Recoil = System.Math.Min(1f, Recoil + System.Math.Min(0.25f, momentum * 0.00035f) * strength);
    }

    public void AddLanding(float sinkSpeed, float strength)
    {
        if (strength <= 0f) return;
        Landing = System.Math.Min(1f, Landing + System.Math.Min(1f, 0.15f + System.Math.Abs(sinkSpeed) * 0.1f) * strength);
    }

    public void Step(float dt)
    {
        if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return;
        Recoil *= (float)System.Math.Exp(-8f * dt);
        Landing *= (float)System.Math.Exp(-4.5f * dt);
        Sonic *= (float)System.Math.Exp(-7f * dt);
        GearLock *= (float)System.Math.Exp(-12f * dt);
    }

    public bool GearTransition(int direction, bool moving, bool enabled, float dt)
    {
        if (!enabled || dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt) ||
            (direction != 1 && direction != -1))
        {
            ResetGear();
            return false;
        }
        bool locked = gearPrimed && gearMoving && !moving && direction == gearDirection;
        gearPrimed = true;
        gearMoving = moving;
        gearDirection = direction;
        if (locked) GearLock = -direction * 0.04f;
        return locked;
    }

    public bool SonicCrossing(float mach, float time)
    {
        if (float.IsNaN(mach) || float.IsInfinity(mach)) return false;
        int side = mach < 0.98f ? -1 : mach > 1.02f ? 1 : 0;
        if (!machPrimed)
        {
            machPrimed = true;
            outsideSide = side;
            machArmed = side != 0;
            return false;
        }
        bool crossed = outsideSide < 0 ? mach >= 1f : outsideSide > 0 && mach <= 1f;
        if (machArmed && crossed && time - lastCrossing >= 2f)
        {
            lastCrossing = time;
            machArmed = false;
            outsideSide = side;
            Sonic = 0.45f;
            return true;
        }
        if (!machArmed && side != 0 && time - lastCrossing >= 2f)
        {
            outsideSide = side;
            machArmed = true;
        }
        if (outsideSide == 0 && side != 0) { outsideSide = side; machArmed = true; }
        return false;
    }

    public void ResetMach() { machPrimed = machArmed = false; outsideSide = 0; lastCrossing = -100f; Sonic = 0f; }
    private void ResetGear() { gearPrimed = gearMoving = false; gearDirection = 0; GearLock = 0f; }
    public void ClearExtra() { Recoil = Landing = 0f; ResetGear(); }
    public void Reset() { ClearExtra(); ResetMach(); }
}

internal enum Warning { None, Bingo, OverG, Terrain, PullUp }

internal struct WarningInput
{
    public float RadarAltM, ClimbMps, G, Fuel01;
    public bool GearDown, Airborne;
}

internal sealed class WarningMath
{
    public const float AglCeilingM = 300f, TerrainAglM = 150f, TerrainSinkMps = 5f, PullUpSeconds = 5f;
    public const float GearDownSinkMps = 10f, OverG = 9.5f, BingoFuel = .15f, BingoRearm = .25f;
    private static readonly float[] Repeat = { 0f, 30f, 3f, 3f, 2.2f };

    private readonly float[] nextAt = new float[5];
    private bool bingoArmed = true;

    public static Warning Ground(WarningInput s)
    {
        if (!s.Airborne || float.IsNaN(s.RadarAltM) || float.IsNaN(s.ClimbMps) || s.RadarAltM >= AglCeilingM || s.ClimbMps >= 0f)
            return Warning.None;
        float sink = -s.ClimbMps;
        if (s.GearDown && sink < GearDownSinkMps) return Warning.None;
        if (s.RadarAltM / sink < PullUpSeconds) return Warning.PullUp;
        return s.RadarAltM < TerrainAglM && sink > TerrainSinkMps ? Warning.Terrain : Warning.None;
    }

    public Warning Step(WarningInput s, float now)
    {
        if (s.Fuel01 > BingoRearm) bingoArmed = true;
        Warning due = Ground(s);
        if (due == Warning.None && s.Airborne && s.G > OverG) due = Warning.OverG;
        if (due == Warning.None && s.Airborne && bingoArmed && s.Fuel01 > 0f && s.Fuel01 <= BingoFuel) due = Warning.Bingo;
        if (due == Warning.None || now < nextAt[(int)due]) return Warning.None;
        nextAt[(int)due] = now + Repeat[(int)due];
        if (due == Warning.Bingo) bingoArmed = false;
        return due;
    }

    public void Reset()
    {
        Array.Clear(nextAt, 0, nextAt.Length);
        bingoArmed = true;
    }
}
