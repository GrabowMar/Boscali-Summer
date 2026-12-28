using System;

namespace BoscaliSummer.Features.Mission.Domain;

/// <summary>
/// How the kaiju's feet go at any speed: a heavy walk that quickens into an amble, both with two feet always down, and a gallop. Every
/// value runs on smoothly with the speed, so no foot jumps when the gait changes; no game types. Feet run fore left, fore right,
/// hind left, hind right.
/// </summary>
internal readonly struct KaijuGait
{
    public const int Feet = 4;
    public const float Walk = 15.7f, Amble = 29.4f, Gallop = 47.2f;

    // When each foot comes down, as the share of the cycle left after it. Walking, each hind foot is followed by the fore foot of its
    // own side; galloping, the hind pair lands and then the fore pair.
    private static readonly float[] Walking = { 0.75f, 0.25f, 0f, 0.5f }, Galloping = { 0.44f, 0.56f, 0f, 0.12f };

    /// <summary>Duty: share of the cycle a foot stands. Rate: cycles per second. Lift: height of a full step.</summary>
    public readonly float Duty, Rate, Lift;
    private readonly float gallop;

    private KaijuGait(float duty, float rate, float lift, float gallop)
    {
        Duty = duty; Rate = rate; Lift = lift; this.gallop = gallop;
    }

    /// <summary>The gait at a speed; gallop runs from 0 (walking) to 1 (galloping).</summary>
    public static KaijuGait At(float speed, float gallop)
    {
        float duty = Mix(Mix(0.68f, 0.5f, (speed - 8f) / (Amble - 8f)), 0.36f, gallop);
        // Animals of every size take strides of about 2.2 leg lengths times Froude^0.3; its legs are 57 m. A standing foot can
        // pass 74 m under its joint.
        float stride = 2.15f * 57f * (float)Math.Pow(Math.Max(speed, 0.1f) * speed / (9.81f * 57f), 0.3);
        stride = Math.Min(stride, 74f / duty);
        float rate = speed < 6f ? 0.13f : speed / stride;
        return new KaijuGait(duty, Math.Max(0.13f, rate), Mix(Mix(9f, 13f, speed / Amble), 18f, gallop), gallop);
    }

    /// <summary>Whether it gallops at this speed. It drops out of a gallop later than it falls into one.</summary>
    public static bool Gallops(float speed, bool already) => speed > (already ? 34f : 38f);

    /// <summary>Degrees a second it can turn.</summary>
    public static float Turn(float speed) =>
        speed < Amble ? Mix(16f, 13f, (speed - Walk) / (Amble - Walk)) : Mix(13f, 9f, (speed - Amble) / (Gallop - Amble));

    private float At(int foot, float cycle)
    {
        float at = cycle + Mix(Walking[foot], Galloping[foot], gallop);
        return at - (float)Math.Floor(at);
    }

    /// <summary>-1 while the foot stands, else how far through its step it is.</summary>
    public float Swing(int foot, float cycle)
    {
        float at = At(foot, cycle);
        return at < Duty ? -1f : (at - Duty) / (1f - Duty);
    }

    /// <summary>How far through its stand a foot is, 0 to 1.</summary>
    public float Stance(int foot, float cycle) => Math.Min(1f, At(foot, cycle) / Duty);

    /// <summary>The point of the cycle at which this foot is about to leave the ground.</summary>
    public float LiftOff(int foot)
    {
        float at = Duty - Mix(Walking[foot], Galloping[foot], gallop);
        return at - (float)Math.Floor(at);
    }

    /// <summary>Height share of a foot along its step: up fast, down hard.</summary>
    public static float Arc(float swing) => swing <= 0f || swing >= 1f ? 0f : (float)Math.Sin(Math.PI * Math.Pow(swing, 0.8));

    /// <summary>Way share of a foot along its step: it peels off, whips forward, reaches past the spot and draws back onto it.</summary>
    public static float Path(float swing) => Ease(swing / 0.86f) * (1f + 0.05f * (float)Math.Sin(Math.PI * Clamp((swing - 0.6f) / 0.4f)));

    /// <summary>Degrees the heel is up: flat for most of the stand, rolling over the toes at its end, folded in the air, toes up to land.</summary>
    public static float PeelStanding(float stance) => 32f * Ease((stance - 0.6f) / 0.4f);
    public static float PeelSwinging(float swing) =>
        swing < 0.3f ? Mix(32f, 52f, Ease(swing / 0.3f)) : swing < 0.85f ? Mix(52f, -10f, Ease((swing - 0.3f) / 0.55f)) : Mix(-10f, 0f, Ease((swing - 0.85f) / 0.15f));

    private static float Clamp(float t) => t < 0f ? 0f : t > 1f ? 1f : t;
    private static float Ease(float t) { t = Clamp(t); return t * t * (3f - 2f * t); }
    private static float Mix(float a, float b, float t) => a + (b - a) * Clamp(t);
}
