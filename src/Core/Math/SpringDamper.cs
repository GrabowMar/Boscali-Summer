using System;

namespace BoscaliSummer.Core.Math;

/// <summary>
/// Standardized zero-allocation easing curves and frame-rate-independent damping helpers.
/// </summary>
public static class AvEase
{
    public const float TwoPi = 6.28318530717958647692f;

    public static float InverseLerp(float a, float b, float v)
    {
        float span = b - a;
        if (MathF.Abs(span) < 1e-6f) return 0f;
        return Scalar.Clamp01((v - a) / span);
    }

    public static float Wrap01(float v)
    {
        float r = v - MathF.Floor(v);
        return r < 0f ? r + 1f : r;
    }

    public static float DampFactor(float sharpness, float dt)
    {
        if (sharpness <= 0f || dt <= 0f || !Scalar.IsFinite(dt)) return 0f;
        return 1f - MathF.Exp(-sharpness * dt);
    }

    public static float EaseOutExpo(float t)
    {
        t = Scalar.Clamp01(t);
        return t >= 1f ? 1f : 1f - MathF.Pow(2f, -10f * t);
    }

    public static float EaseInExpo(float t)
    {
        t = Scalar.Clamp01(t);
        return t <= 0f ? 0f : MathF.Pow(2f, 10f * t - 10f);
    }

    public static float EaseOutCubic(float t)
    {
        t = Scalar.Clamp01(t);
        float u = 1f - t;
        return 1f - u * u * u;
    }

    public static float EaseInOutCubic(float t)
    {
        t = Scalar.Clamp01(t);
        if (t < 0.5f) return 4f * t * t * t;
        float u = -2f * t + 2f;
        return 1f - u * u * u * 0.5f;
    }

    public static float EaseOutBack(float t, float overshoot = 1.70158f)
    {
        t = Scalar.Clamp01(t);
        float c3 = overshoot + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + overshoot * u * u;
    }
}

/// <summary>
/// Zero-allocation 2nd-order sub-stepped spring-damper for needles, bars, thrust ribbons,
/// compass headings, and smooth HUD/MFD motion.
/// </summary>
public struct SpringDamper
{
    public float Value;
    public float Velocity;

    public SpringDamper(float initialValue)
    {
        Value = initialValue;
        Velocity = 0f;
    }

    public void Snap(float value)
    {
        Value = value;
        Velocity = 0f;
    }

    public float Step(float target, float dt, float omega = 14f, float zeta = 0.85f)
    {
        if (dt <= 0f || !Scalar.IsFinite(dt) || !Scalar.IsFinite(target))
            return Value;

        omega = MathF.Max(0.1f, omega);
        zeta = MathF.Max(0.05f, zeta);

        // Sub-step large dt values so underdamped springs stay stable across frame hitches.
        const float MaxSubDt = 1f / 120f;
        float remaining = MathF.Min(dt, 0.25f);
        float omegaSq = omega * omega;
        float twoZetaOmega = 2f * zeta * omega;

        while (remaining > 0f)
        {
            float h = remaining > MaxSubDt ? MaxSubDt : remaining;
            float disp = Value - target;
            float accel = -omegaSq * disp - twoZetaOmega * Velocity;
            Velocity += accel * h;
            Value += Velocity * h;
            remaining -= h;
        }

        if (IsSettled(target, 0.0005f))
        {
            Value = target;
            Velocity = 0f;
        }

        return Value;
    }

    public float StepAngleDeg(float targetDeg, float dt, float omega = 14f, float zeta = 0.85f)
    {
        if (!Scalar.IsFinite(targetDeg)) return Value;
        float continuousTarget = Value + Scalar.Wrap180(targetDeg - Value);
        float next = Step(continuousTarget, dt, omega, zeta);
        Value = Scalar.Wrap360(next);
        return Value;
    }

    public readonly bool IsSettled(float target, float epsilon = 0.001f) =>
        MathF.Abs(Value - target) <= epsilon && MathF.Abs(Velocity) <= epsilon * 4f;
}

/// <summary>
/// Paired 2D 2nd-order spring-damper for reticle pips, HUD callouts, and smooth cursor tracking.
/// </summary>
public struct SpringDamper2D
{
    public SpringDamper X;
    public SpringDamper Y;

    public SpringDamper2D(float x, float y)
    {
        X = new SpringDamper(x);
        Y = new SpringDamper(y);
    }

    public void Snap(float x, float y)
    {
        X.Snap(x);
        Y.Snap(y);
    }

    public void Step(float targetX, float targetY, float dt, out float outX, out float outY, float omega = 14f, float zeta = 0.85f)
    {
        outX = X.Step(targetX, dt, omega, zeta);
        outY = Y.Step(targetY, dt, omega, zeta);
    }

    public readonly bool IsSettled(float targetX, float targetY, float epsilon = 0.001f) =>
        X.IsSettled(targetX, epsilon) && Y.IsSettled(targetY, epsilon);
}
