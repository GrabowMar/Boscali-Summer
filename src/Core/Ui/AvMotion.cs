using System;
using UnityEngine;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Timings and steps for page animation, such as hover colour fades and the bar gliding between tabs, which jump straight
/// to the end when reduced motion is set.
/// </summary>
public static class AvMotion
{
    public const float HoverSeconds = 0.045f;
    public const float PressSeconds = 0.02f;
    public const float TabGlideSeconds = 0.075f;
    public const float ScrollSharpness = 68f;

    public static bool ReducedMotion { get; private set; }
    public static int Revision { get; private set; }
    public static event Action Changed;

    public static void Configure(bool reducedMotion)
    {
        if (ReducedMotion == reducedMotion) return;
        ReducedMotion = reducedMotion;
        Revision++;
        Changed?.Invoke();
    }

    public static Color StepColor(Color current, Color target, float dt, float duration = HoverSeconds)
    {
        if (ReducedMotion || duration <= 0f || dt <= 0f) return target;
        float k = 1f - Mathf.Exp(-dt * (6f / duration));
        Color next = Color.Lerp(current, target, k);
        return ColorEqual(next, target) ? target : next;
    }

    public static bool ColorEqual(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) + Mathf.Abs(a.a - b.a) < 0.004f;

    public static void StepTabGlide(RectTransform bar, Vector3 from, Vector3 to, float t, float tabHeight)
    {
        if (bar == null) return;
        float clamped = ReducedMotion ? 1f : Mathf.Clamp01(t);
        float lead = 1f - Mathf.Pow(1f - Mathf.Clamp01(clamped * 1.5f), 3f);
        float trail = 1f - Mathf.Pow(1f - clamped, 3f);
        bool right = to.x >= from.x;
        float headFrom = right ? from.x + from.z : from.x, headTo = right ? to.x + to.z : to.x;
        float tailFrom = right ? from.x : from.x + from.z, tailTo = right ? to.x : to.x + to.z;
        float head = Mathf.Lerp(headFrom, headTo, lead), tail = Mathf.Lerp(tailFrom, tailTo, trail);
        float y = Mathf.Lerp(from.y, to.y, lead) + tabHeight - 2f;
        AvLay.Place(bar, Mathf.Min(head, tail), y, Mathf.Abs(head - tail), 2f);
    }
}
