using System;

namespace BoscaliSummer.Core.State;

internal static class ProgressionState
{
    public static Func<ulong, string, int> PerkGradeProvider;
    public static Func<int> AvailablePointsProvider { get; set; }

    public static bool Available => PerkGradeProvider != null;
    public static int AvailablePoints => AvailablePointsProvider?.Invoke() ?? 0;

    public static int GetPerkGrade(ulong playerId, string lane) =>
        PerkGradeProvider != null ? PerkGradeProvider(playerId, lane) : 0;

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        PerkGradeProvider = null;
        AvailablePointsProvider = null;
    }
}
