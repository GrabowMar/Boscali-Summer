namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Works out how many bytes of video memory a render texture takes, and scales particle and decal counts down for lower
/// graphics quality without reaching zero.
/// </summary>
internal readonly struct FxBudget
{
    public int MaxRtBytes { get; }
    public int MaxPasses { get; }
    public int MaxVoices { get; }
    public bool ScalesWithQuality { get; }

    public FxBudget(int maxRtBytes, int maxPasses, int maxVoices, bool scalesWithQuality)
    {
        MaxRtBytes = System.Math.Max(0, maxRtBytes);
        MaxPasses = System.Math.Max(0, maxPasses);
        MaxVoices = System.Math.Max(0, maxVoices);
        ScalesWithQuality = scalesWithQuality;
    }

    public static long RtBytes(int width, int height, int colourBitsPerPixel, int depthBits)
    {
        if (width <= 0 || height <= 0) return 0;
        long pixels = (long)width * height;
        return pixels * System.Math.Max(8, colourBitsPerPixel) / 8 + pixels * System.Math.Max(0, depthBits) / 8;
    }

    public static int ScaleCount(int full, float scale)
    {
        if (full <= 0) return 0;
        if (scale >= 1f) return full;
        if (scale <= 0f) return 1;
        return System.Math.Max(1, (int)System.Math.Round(full * scale));
    }

    public static float CompensateSize(float baseSize, float countScale)
    {
        if (baseSize <= 0f || countScale >= 0.99f) return baseSize;
        float clamped = countScale < 0.25f ? 0.25f : countScale;
        return baseSize / (float)System.Math.Sqrt(clamped);
    }

    public static int ColourBits(UnityEngine.RenderTextureFormat format)
    {
        switch (format)
        {
            case UnityEngine.RenderTextureFormat.R8:
                return 8;
            case UnityEngine.RenderTextureFormat.RHalf:
            case UnityEngine.RenderTextureFormat.R16:
            case UnityEngine.RenderTextureFormat.ARGB4444:
            case UnityEngine.RenderTextureFormat.ARGB1555:
            case UnityEngine.RenderTextureFormat.RGB565:
                return 16;
            case UnityEngine.RenderTextureFormat.RGHalf:
            case UnityEngine.RenderTextureFormat.RFloat:
            case UnityEngine.RenderTextureFormat.RInt:
                return 32;
            case UnityEngine.RenderTextureFormat.ARGBHalf:
            case UnityEngine.RenderTextureFormat.RGFloat:
            case UnityEngine.RenderTextureFormat.RGInt:
                return 64;
            case UnityEngine.RenderTextureFormat.ARGBFloat:
            case UnityEngine.RenderTextureFormat.ARGBInt:
                return 128;
            default:
                return 32;
        }
    }

    public static int ColourBits(string formatName)
    {
        if (string.IsNullOrEmpty(formatName)) return 32;
        switch (formatName)
        {
            case "R8": return 8;
            case "RHalf": case "R16": case "ARGB4444": case "ARGB1555": case "RGB565": return 16;
            case "RGHalf": case "RFloat": case "RInt": return 32;
            case "ARGBHalf": case "RGFloat": case "RGInt": return 64;
            case "ARGBFloat": case "ARGBInt": return 128;
            default: return 32;
        }
    }
}
