namespace BoscaliSummer.Core.Math;

/// <summary>What enemy heat (0 to 1) means: the level it reads as, and how much more enemies want that aircraft as a target.</summary>
internal static class HeatLevels
{
    public const int Count = 5, AcePair = 4, AceWing = 5;
    private const float Release = 0.03f;
    private static readonly float[] Thresholds = { 0.05f, 0.25f, 0.50f, 0.75f, 1f };
    private static readonly string[] Names = { "CALM", "NOTICED", "TRACKED", "MARKED", "LOCKED", "HUNTED" };
    private static readonly float[] FocusScale = { 1f, 1f, 1.2f, 1.5f, 1.8f, 2.2f };

    public static string Name(int level) => Names[level];
    public static float Focus(int level) => FocusScale[level];

    /// <summary>0 = calm. The level already held is kept until heat falls clearly below it, so it does not flicker.</summary>
    public static int LevelFor(float heat, int current)
    {
        int level = 0;
        while (level < Count && heat >= Thresholds[level] - (level < current ? Release : 0f)) level++;
        return level;
    }
}
