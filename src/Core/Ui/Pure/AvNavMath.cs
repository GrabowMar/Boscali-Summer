using System;

namespace BoscaliSummer.Core.Ui.Pure;

public enum AvInputDevice : byte
{
    KeyboardMouse = 0,
    Gamepad = 1,
    Hotas = 2,
}

public enum AvNavAction : byte
{
    None = 0,
    Up = 1,
    Down = 2,
    Left = 3,
    Right = 4,
    Submit = 5,
    Cancel = 6,
    PrevPage = 7,
    NextPage = 8,
    PrevSubTab = 9,
    NextSubTab = 10,
    PrimaryAction = 11,
    SecondaryAction = 12,
    PageUp = 13,
    PageDown = 14,
}

public readonly struct AvNavRect
{
    public readonly float X;
    public readonly float Y;
    public readonly float W;
    public readonly float H;

    public AvNavRect(float x, float y, float w, float h)
    {
        X = x;
        Y = y;
        W = w;
        H = h;
    }

    public float CenterX => X + W * 0.5f;
    public float CenterY => Y + H * 0.5f;
}

public readonly struct AvNavFrame
{
    public readonly AvNavAction Action;
    public readonly float ScrollY;
    public readonly float AdjustX;
    public readonly float OrbitX;
    public readonly float OrbitY;
    public readonly AvInputDevice Device;
    public readonly bool PointerMoved;
    public readonly bool HasInput;

    public AvNavFrame(
        AvNavAction action,
        float scrollY,
        float adjustX,
        float orbitX,
        float orbitY,
        AvInputDevice device,
        bool pointerMoved,
        bool hasInput)
    {
        Action = action;
        ScrollY = scrollY;
        AdjustX = adjustX;
        OrbitX = orbitX;
        OrbitY = orbitY;
        Device = device;
        PointerMoved = pointerMoved;
        HasInput = hasInput;
    }
}

/// <summary>A class, not a struct: a struct in a readonly field forgets every step, and a held direction then fires each frame.</summary>
public sealed class AvRepeatGate
{
    public const float InitialDelay = 0.34f;
    public const float RepeatInterval = 0.085f;
    public const float FastInterval = 0.055f;
    private const int FastAfterRepeats = 6;

    private bool held;
    private float nextAt;
    private int repeats;

    public bool Step(bool isHeld, float now)
    {
        if (!isHeld)
        {
            held = false;
            repeats = 0;
            return false;
        }
        if (!held)
        {
            held = true;
            repeats = 0;
            nextAt = now + InitialDelay;
            return true;
        }
        if (now < nextAt) return false;
        repeats++;
        nextAt = now + (repeats >= FastAfterRepeats ? FastInterval : RepeatInterval);
        return true;
    }

    public void Reset()
    {
        held = false;
        repeats = 0;
        nextAt = 0f;
    }
}

public struct AvActionBuffer
{
    public const float WindowSeconds = 0.14f;

    private AvNavAction pending;
    private float pushedAt;

    public void Push(AvNavAction action, float now)
    {
        if (action == AvNavAction.None) return;
        pending = action;
        pushedAt = now;
    }

    public bool Consume(AvNavAction action, float now)
    {
        if (action == AvNavAction.None || pending != action) return false;
        if (now - pushedAt > WindowSeconds || now < pushedAt)
        {
            pending = AvNavAction.None;
            return false;
        }
        pending = AvNavAction.None;
        return true;
    }

    public void Clear()
    {
        pending = AvNavAction.None;
        pushedAt = 0f;
    }
}

public static class AvNavMath
{
    private const float ConeCos = 0.25f;
    private const float OrthoWeight = 2.6f;

    public static void ApplyRadialDeadzone(
        float x,
        float y,
        float deadzone,
        float curve,
        out float outX,
        out float outY)
    {
        outX = 0f;
        outY = 0f;
        if (float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y)) return;
        if (deadzone < 0f || deadzone >= 1f || curve <= 0f) return;

        float mag = (float)System.Math.Sqrt(x * x + y * y);
        if (mag <= deadzone || mag <= 1e-6f) return;

        float scaled = (mag - deadzone) / (1f - deadzone);
        if (scaled > 1f) scaled = 1f;
        float shaped = curve == 1f ? scaled : (float)System.Math.Pow(scaled, curve);
        float scale = shaped / mag;
        outX = x * scale;
        outY = y * scale;
    }

    public static AvInputDevice ClassifyDevice(string hardwareName, int buttonCount, int axisCount)
    {
        if (!string.IsNullOrEmpty(hardwareName))
        {
            if (ContainsOrdinalIgnoreCase(hardwareName, "vkb") ||
                ContainsOrdinalIgnoreCase(hardwareName, "virpil") ||
                ContainsOrdinalIgnoreCase(hardwareName, "warthog") ||
                ContainsOrdinalIgnoreCase(hardwareName, "winwing") ||
                ContainsOrdinalIgnoreCase(hardwareName, "t.16000") ||
                ContainsOrdinalIgnoreCase(hardwareName, "t16000") ||
                ContainsOrdinalIgnoreCase(hardwareName, "thrustmaster") ||
                ContainsOrdinalIgnoreCase(hardwareName, "saitek") ||
                ContainsOrdinalIgnoreCase(hardwareName, "hotas") ||
                ContainsOrdinalIgnoreCase(hardwareName, "x52") ||
                ContainsOrdinalIgnoreCase(hardwareName, "x56") ||
                ContainsOrdinalIgnoreCase(hardwareName, "gladiator") ||
                ContainsOrdinalIgnoreCase(hardwareName, "throttle") ||
                ContainsOrdinalIgnoreCase(hardwareName, "rudder") ||
                ContainsOrdinalIgnoreCase(hardwareName, "flight stick") ||
                ContainsOrdinalIgnoreCase(hardwareName, "stick") ||
                ContainsOrdinalIgnoreCase(hardwareName, "ch fighterstick"))
            {
                return AvInputDevice.Hotas;
            }

            if (ContainsOrdinalIgnoreCase(hardwareName, "xbox") ||
                ContainsOrdinalIgnoreCase(hardwareName, "xinput") ||
                ContainsOrdinalIgnoreCase(hardwareName, "dualsense") ||
                ContainsOrdinalIgnoreCase(hardwareName, "dualshock") ||
                ContainsOrdinalIgnoreCase(hardwareName, "playstation") ||
                ContainsOrdinalIgnoreCase(hardwareName, "switch pro") ||
                ContainsOrdinalIgnoreCase(hardwareName, "joy-con") ||
                ContainsOrdinalIgnoreCase(hardwareName, "gamepad") ||
                ContainsOrdinalIgnoreCase(hardwareName, "controller"))
            {
                return buttonCount > 22 ? AvInputDevice.Hotas : AvInputDevice.Gamepad;
            }
        }

        if (buttonCount > 20 || axisCount >= 8) return AvInputDevice.Hotas;
        return AvInputDevice.Gamepad;
    }

    public static int PickBestNeighbor(
        in AvNavRect current,
        ReadOnlySpan<AvNavRect> candidates,
        int currentIndex,
        int dirX,
        int dirY)
    {
        if (candidates.Length == 0) return -1;
        if (dirX == 0 && dirY == 0) return currentIndex >= 0 && currentIndex < candidates.Length ? currentIndex : 0;

        float len = (float)System.Math.Sqrt(dirX * dirX + dirY * dirY);
        float nx = dirX / len;
        float ny = dirY / len;
        float cx = current.CenterX;
        float cy = current.CenterY;

        int bestIdx = -1;
        float bestScore = float.MaxValue;

        for (int i = 0; i < candidates.Length; i++)
        {
            if (i == currentIndex) continue;
            AvNavRect c = candidates[i];
            float dx = c.CenterX - cx;
            float dy = c.CenterY - cy;
            float distSq = dx * dx + dy * dy;
            if (distSq < 1e-4f) continue;

            float primary = dx * nx + dy * ny;
            if (primary <= 0.5f) continue;

            float dist = (float)System.Math.Sqrt(distSq);
            if (primary / dist < ConeCos) continue;

            float ortho = (float)System.Math.Abs(dx * (-ny) + dy * nx);
            float score = primary + OrthoWeight * ortho;
            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        if (bestIdx >= 0) return bestIdx;

        // Fallback: closest candidate strictly ahead along the requested axis (ignoring cone width).
        float fallbackScore = float.MaxValue;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (i == currentIndex) continue;
            AvNavRect c = candidates[i];
            float dx = c.CenterX - cx;
            float dy = c.CenterY - cy;
            float primary = dx * nx + dy * ny;
            if (primary <= 0.5f) continue;
            float ortho = (float)System.Math.Abs(dx * (-ny) + dy * nx);
            float score = primary + OrthoWeight * 1.5f * ortho;
            if (score < fallbackScore)
            {
                fallbackScore = score;
                bestIdx = i;
            }
        }

        return bestIdx;
    }

    private static bool ContainsOrdinalIgnoreCase(string source, string value) =>
        source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
}
