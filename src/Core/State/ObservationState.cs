using System;

namespace BoscaliSummer.Core.State;

internal readonly struct ObservationPoint
{
    public readonly float X, Y, Z, RecordedAt, Range;
    public readonly string Source;

    public ObservationPoint(float x, float y, float z, float recordedAt, float range, string source)
    {
        X = x;
        Y = y;
        Z = z;
        RecordedAt = recordedAt;
        Range = range;
        Source = source;
    }
}

internal static class ObservationState
{
    public delegate bool Reader(out ObservationPoint point);

    private static Func<bool> canCapture;
    private static Func<bool> capture;
    private static Reader reader;
    private static Action clear;

    public static bool Available => reader != null;
    public static bool CanCapture => canCapture != null && canCapture();
    public static bool Capture() => capture != null && capture();

    public static bool TryGet(out ObservationPoint point)
    {
        if (reader != null) return reader(out point);
        point = default;
        return false;
    }

    public static void Clear() => clear?.Invoke();

    public static void Bind(Func<bool> onCanCapture, Func<bool> onCapture, Reader onTryGet, Action onClear)
    {
        canCapture = onCanCapture;
        capture = onCapture;
        reader = onTryGet;
        clear = onClear;
    }

    public static void Unbind()
    {
        canCapture = capture = null;
        reader = null;
        clear = null;
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings() => Unbind();
}
