using System;

namespace BoscaliSummer.Core.State;

/// <summary>Tells OPS which authorisation grade a player has earned in Space, Cyber or SOF; answers grade 0 while pilot progression is off.</summary>
internal static class ProgressionState
{
    public static Func<ulong, string, int> AuthorizationGradeProvider;

    public static bool Available => AuthorizationGradeProvider != null;

    /// <summary>The player's grade in an authorization lane (1 before any pick: grade 1 is held from the start); 0 while progression is off.</summary>
    public static int GetAuthorizationGrade(ulong playerId, string lane) =>
        AuthorizationGradeProvider != null ? AuthorizationGradeProvider(playerId, lane) : 0;

    public static int GetAuthorizationGrade(ulong playerId, AuthLane lane) =>
        GetAuthorizationGrade(playerId, AuthorizationCatalog.LaneName(lane));

    public static void ResetForScene()
    {
    }

    public static void ClearBindings()
    {
        AuthorizationGradeProvider = null;
    }
}
