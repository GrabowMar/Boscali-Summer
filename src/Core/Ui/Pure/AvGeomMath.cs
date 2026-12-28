namespace BoscaliSummer.Core.Ui.Pure;

public struct AvV2
{
    public float X, Y;
    public AvV2(float x, float y) { X = x; Y = y; }
}

public struct AvChamfer
{
    public float TL, TR, BR, BL;
    public static AvChamfer All(float c) => new AvChamfer { TL = c, TR = c, BR = c, BL = c };
    public static AvChamfer Diagonal(float c) => new AvChamfer { TR = c, BL = c };
}

/// <summary>Pure maths for segmented bars: how many segments of a gauge or boot progress bar are lit for a value between 0 and 1.</summary>
public static class AvMeshMath
{
    public static int SegmentsLit(int segments, float value01)
    {
        if (segments <= 0 || float.IsNaN(value01)) return 0;
        float v = value01 < 0 ? 0 : value01 > 1 ? 1 : value01;
        return System.Math.Min(segments, (int)System.Math.Floor(v * segments + 1e-4f));
    }
}
