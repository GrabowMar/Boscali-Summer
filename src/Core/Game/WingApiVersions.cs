using System;

namespace BoscaliSummer.Core.Game
{
    internal static class WingApiVersions
    {
        internal static bool IsWingMember(int[] boardIds, Func<int, bool> apiContains, int persistentIdHash)
        {
            if (boardIds != null && boardIds.Length > 0)
            {
                for (int i = 0; i < boardIds.Length; i++)
                    if (boardIds[i] == persistentIdHash) return true;
                return false;
            }
            return apiContains != null && apiContains(persistentIdHash);
        }
    }
}
