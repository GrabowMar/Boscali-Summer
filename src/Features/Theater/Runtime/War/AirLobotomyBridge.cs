using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// Runtime wingman lobotomy mode for aircraft managed by TheaterAirDirector.
/// </summary>
internal enum AirWingmanMode : byte
{
    None              = 0,
    PackageLead       = 1,
    LobotomizedFollow = 2,
    Engaging          = 3,
    Rtb               = 4,
}

/// <summary>
/// Server-side formation slot and lobotomy entry for a live aircraft in a WarAirPackage.
/// SlotWorldPos is stored in GlobalPosition coordinates (GlobalPosition.AsVector3()).
/// </summary>
internal struct AirUnitLobotomyEntry
{
    public int PackageId;
    public AirWingmanMode Mode;
    public bool IsRotary;
    public PersistentID LeaderId;
    public Vector3 SlotWorldPos;
    public Vector3 SlotVelocity;
    public float SlotUpdatedAt;
    public float TargetAltitudeM;
    public PersistentID AssignedTargetId;
    public float WakeUntilTime;
}

/// <summary>
/// Runtime seam implemented by TheaterAirDirector and consumed by WarSpineService.
/// Lives in Runtime/War so Domain/War/WarAirTypes.cs stays pure C# for offline unit tests.
/// </summary>
internal interface IWarAirDirector
{
    void Tick(WarModel model, float gameTime, WarSideMap sideMap, IReadOnlyList<Unit> liveUnits);
    WarOrderResult TryLaunchPackage(
        WarModel model,
        WarSideMap sideMap,
        byte side,
        WarAirPackageKind kind,
        int targetFrontId,
        int targetZoneId,
        int baseZoneId,
        WarFormationSize size,
        bool playerOrdered);
    WarOrderResult SetDoctrine(WarModel model, byte side, WarAirPriority priority, WarFormationSize size);
    WarAirDoctrineView ReadDoctrineView(WarModel model, WarSideMap sideMap, byte side);
    void CountSideAirTelemetry(byte side, out int friendlySorties, out int enemySpotted);
    void ResetForScene();
}

/// <summary>
/// Zero-alloc static lookup table populated by TheaterAirDirector and read O(1) by
/// AirLobotomyPatches and AirMissionStationPatch. Cleared on scene reset and teardown.
/// </summary>
internal static class AirLobotomyBridge
{
    private static readonly Dictionary<PersistentID, AirUnitLobotomyEntry> entries =
        new Dictionary<PersistentID, AirUnitLobotomyEntry>(128);
    private static readonly List<PersistentID> pruneScratch = new List<PersistentID>(64);

    internal static bool HasAny => entries.Count > 0;
    internal static int Count => entries.Count;

    internal static int CountByMode(AirWingmanMode mode)
    {
        int count = 0;
        foreach (AirUnitLobotomyEntry entry in entries.Values)
            if (entry.Mode == mode)
                count++;
        return count;
    }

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
