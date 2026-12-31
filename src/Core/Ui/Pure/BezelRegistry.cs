using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>
/// Remembers which button beside the cockpit screen each mod page has taken, trying the preferred side first and then the
/// other, so that two pages never share one.
/// </summary>
public static class BezelRegistry
{
    private static readonly object Sync = new();
    private static readonly Dictionary<string, (bool Left, int Slot)> claims =
        new(StringComparer.Ordinal);

    public delegate bool SlotFree(bool leftColumn, int index);

    public static bool TryClaim(
        string id, bool preferLeft, int leftCount, int rightCount,
        SlotFree isFree, out bool left, out int slot)
    {
        left = preferLeft;
        slot = -1;
        if (string.IsNullOrEmpty(id) || isFree == null) return false;
        if (leftCount < 0) leftCount = 0;
        if (rightCount < 0) rightCount = 0;

        lock (Sync)
        {
            if (claims.TryGetValue(id, out (bool Left, int Slot) existing))
            {
                left = existing.Left;
                slot = existing.Slot;
                return true;
            }

            if (TryOccupy(id, preferLeft, preferLeft ? leftCount : rightCount, isFree, out left, out slot))
                return true;

            if (TryOccupy(id, !preferLeft, preferLeft ? rightCount : leftCount, isFree, out left, out slot))
                return true;

            return false;
        }
    }

    public static bool CanAutoInstall(string activeSceneName, bool isPlayableState) =>
        isPlayableState && !string.Equals(activeSceneName, "MainMenu", StringComparison.OrdinalIgnoreCase);

    public static void Release(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (Sync)
        {
            claims.Remove(id);
        }
    }

    private static bool TryOccupy(
        string id, bool left, int count, SlotFree isFree,
        out bool resultLeft, out int slot)
    {
        resultLeft = left;
        slot = -1;
        for (int i = 0; i < count; i++)
        {
            if (Taken(left, i)) continue;
            if (!isFree(left, i)) continue;
            claims[id] = (left, i);
            slot = i;
            return true;
        }
        return false;
    }

    private static bool Taken(bool left, int slot)
    {
        foreach (KeyValuePair<string, (bool Left, int Slot)> entry in claims)
        {
            if (entry.Value.Left == left && entry.Value.Slot == slot)
                return true;
        }
        return false;
    }
}
