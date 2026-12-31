using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Runtime wingman lobotomy mode for AI aircraft tracked by UnitLobotomy.
/// </summary>
internal enum AirWingmanMode : byte
{
    None              = 0,
    /// <summary>Transit/follow state with expensive periodic AI scans suppressed.</summary>
    LobotomizedFollow = 2,
    /// <summary>The game's combat AI flies it, against an assigned target if set.</summary>
    Engaging          = 3,
    /// <summary>Going home on its own, short of fuel.</summary>
    Rtb               = 4,
}

/// <summary>What a live tracked AI aircraft is doing, on the server.</summary>
internal struct AirUnitLobotomyEntry
{
    public AirWingmanMode Mode;
    public PersistentID AssignedTargetId;
    public float WakeUntilTime;
}

/// <summary>
/// Zero-alloc static lookup table read O(1) by AirLobotomyPatches and GroundLobotomyPatches.
/// Cleared on scene reset and teardown.
/// </summary>
internal static class AirLobotomyBridge
{
    private static readonly Dictionary<PersistentID, AirUnitLobotomyEntry> entries =
        new Dictionary<PersistentID, AirUnitLobotomyEntry>(128);
    private static readonly List<PersistentID> pruneScratch = new List<PersistentID>(64);

    internal static bool HasAny => entries.Count > 0;
    internal static int Count => entries.Count;

    internal static void SetEntry(PersistentID id, in AirUnitLobotomyEntry entry)
    {
        if (!id.IsValid) return;
        if (entry.Mode == AirWingmanMode.None)
        {
            entries.Remove(id);
            return;
        }
        entries[id] = entry;
    }

    internal static bool TryGet(PersistentID id, out AirUnitLobotomyEntry entry)
    {
        if (!id.IsValid || entries.Count == 0 || UnitControlState.IsUnitPossessed(id))
        {
            entry = default;
            return false;
        }
        return entries.TryGetValue(id, out entry);
    }

    internal static bool WakeToEngage(
        PersistentID id,
        float wakeDurationSeconds,
        float now,
        PersistentID assignedTargetId = default)
    {
        if (!id.IsValid || !entries.TryGetValue(id, out AirUnitLobotomyEntry entry))
            return false;

        bool changed = entry.Mode != AirWingmanMode.Engaging;
        entry.Mode = AirWingmanMode.Engaging;
        if (assignedTargetId.IsValid)
            entry.AssignedTargetId = assignedTargetId;
        float until = now + MathF.Max(1f, wakeDurationSeconds);
        if (until > entry.WakeUntilTime)
            entry.WakeUntilTime = until;
        entries[id] = entry;
        return changed;
    }

    internal static void Release(PersistentID id)
    {
        if (!id.IsValid) return;
        entries.Remove(id);
    }

    internal static void Remove(PersistentID id)
    {
        if (!id.IsValid) return;
        entries.Remove(id);
    }

    internal static void PruneMissing(HashSet<PersistentID> activeIds)
    {
        if (entries.Count == 0) return;
        if (activeIds == null || activeIds.Count == 0)
        {
            entries.Clear();
            return;
        }

        pruneScratch.Clear();
        foreach (PersistentID id in entries.Keys)
            if (!activeIds.Contains(id))
                pruneScratch.Add(id);

        for (int i = 0; i < pruneScratch.Count; i++)
            entries.Remove(pruneScratch[i]);
        pruneScratch.Clear();
    }

    internal static void Reset()
    {
        entries.Clear();
        pruneScratch.Clear();
    }
}
