using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Runtime.TheaterOps;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// Server-side lobotomy and group-steering flags for a War-managed ground unit.
/// Read O(1) by Harmony patches in Features/Theater/Patches/TheaterOps.
/// </summary>
[Flags]
internal enum GroundLobotomyFlags : byte
{
    None            = 0,
    ManagedByWar    = 1 << 0,
    IsGroupLeader   = 1 << 1,
    IsGroupFollower = 1 << 2,
    IsSensorLead    = 1 << 3,
    SettledHold     = 1 << 4,
    FarLod          = 1 << 5,
    SuppressSidecar = 1 << 6,
}

/// <summary>
/// Server-side Battle Group control and lobotomy metadata for a single live ground unit.
/// DirectDestPos and SlotWorldTarget are stored in GlobalPosition coordinates
/// (GlobalPosition.AsVector3()) so distance checks remain invariant across floating-origin shifts.
/// </summary>
internal struct GroundUnitControlEntry
{
    public int GroupId;
    public WarGroupStance GroupStance;
    public GroundLobotomyFlags Flags;
    public PersistentID LeaderId;
    public Vector3 SlotWorldTarget;
    public float SlotUpdatedAt;
    public bool IsOnBridgeOrRoad;
    public bool ManagedSupport;
    public float DamageWeightMult;
    public bool DirectWaypointActive;
    public Vector3 DirectDestPos;
}

/// <summary>
/// Strategic trench-building directive published by WarSpineService for TrenchManager.
/// Points are in GlobalPosition XZ coordinates.
/// </summary>
internal sealed class TrenchFrontDirective
{
    public int FrontId;
    public int LinkId;
    public byte Side;
    public int FactionHqId;
    public FactionHQ OwnerHq;
    public bool IsFallbackLine;
    public bool IsPlayerDrawn;
    public bool HasEngineerSupport;
    public float Priority;
    public float TrenchSpeedMult = 1f;
    public WarPoint[] Points = Array.Empty<WarPoint>();
}

/// <summary>
/// Live 3D trench earthwork telemetry published by TrenchManager for WarSpineService and Tab 4 Intel.
/// </summary>
internal readonly struct TrenchLiveStatus
{
    public readonly int LineId;
    public readonly int FrontId;
    public readonly int LinkId;
    public readonly int OwnerHqId;
    public readonly byte Stage;
    public readonly float Progress01;
    public readonly int DefenderCount;
    public readonly bool Suppressed;
    public readonly bool Overrun;
    public readonly float CenterX;
    public readonly float CenterZ;

    public TrenchLiveStatus(
        int lineId,
        int frontId,
        int linkId,
        int ownerHqId,
        byte stage,
        float progress01,
        int defenderCount,
        bool suppressed,
        bool overrun,
        float centerX,
        float centerZ)
    {
        LineId = lineId;
        FrontId = frontId;
        LinkId = linkId;
        OwnerHqId = ownerHqId;
        Stage = stage;
        Progress01 = progress01;
        DefenderCount = defenderCount;
        Suppressed = suppressed;
        Overrun = overrun;
        CenterX = centerX;
        CenterZ = centerZ;
    }
}

/// <summary>
/// Bidirectional zero-alloc feed between WarSpineService (directives and trench_speed)
/// and TrenchManager (live 3D earthwork stages and defender counts).
/// </summary>
internal sealed class TrenchWarDirectiveFeed
{
    private const int MaxDirectives = 64;
    private const int MaxLiveLines = 16;

    private readonly List<TrenchFrontDirective> fronts = new List<TrenchFrontDirective>(MaxDirectives);
    private readonly List<TrenchFrontDirective> directivePool = new List<TrenchFrontDirective>(MaxDirectives);
    private readonly Dictionary<int, float> factionSpeedMults = new Dictionary<int, float>(8);
    private readonly List<TrenchLiveStatus> liveLines = new List<TrenchLiveStatus>(MaxLiveLines);

    private int lastDirectiveHash;

    public IReadOnlyList<TrenchFrontDirective> Fronts => fronts;
    public IReadOnlyList<TrenchLiveStatus> LiveLines => liveLines;
    public int ActiveLineCount => liveLines.Count;
    public float GlobalTrenchSpeedMult { get; private set; } = 1f;
    public int DirectiveRevision { get; private set; }
    public int LiveRevision { get; private set; }

    public void BeginDirectiveUpdate(float globalSpeedMult = 1f)
    {
        GlobalTrenchSpeedMult = ClampSpeedMult(globalSpeedMult);
        for (int i = 0; i < fronts.Count; i++)
        {
            TrenchFrontDirective d = fronts[i];
            d.OwnerHq = null;
            d.Points = Array.Empty<WarPoint>();
            if (directivePool.Count < MaxDirectives) directivePool.Add(d);
        }
        fronts.Clear();
        factionSpeedMults.Clear();
    }

    public void SetFactionSpeedMult(int factionHqId, float speedMult)
    {
        if (factionHqId == 0) return;
        factionSpeedMults[factionHqId] = ClampSpeedMult(speedMult);
    }

    public void AddDirective(
        int frontId,
        int linkId,
        byte side,
        FactionHQ ownerHq,
        bool isFallbackLine,
        bool isPlayerDrawn,
        bool hasEngineerSupport,
        float priority,
        float trenchSpeedMult,
        WarPoint[] points)
    {
        if (fronts.Count >= MaxDirectives || ownerHq == null || points == null || points.Length < 2) return;

        TrenchFrontDirective entry;
        if (directivePool.Count > 0)
        {
            int last = directivePool.Count - 1;
            entry = directivePool[last];
            directivePool.RemoveAt(last);
        }
        else
        {
            entry = new TrenchFrontDirective();
        }

        entry.FrontId = frontId;
        entry.LinkId = linkId;
        entry.Side = side;
        entry.FactionHqId = ownerHq.GetInstanceID();
        entry.OwnerHq = ownerHq;
        entry.IsFallbackLine = isFallbackLine;
        entry.IsPlayerDrawn = isPlayerDrawn;
        entry.HasEngineerSupport = hasEngineerSupport;
        entry.Priority = float.IsFinite(priority) ? Mathf.Clamp01(priority) : 0.5f;
        entry.TrenchSpeedMult = ClampSpeedMult(trenchSpeedMult);
        entry.Points = points;
        fronts.Add(entry);
    }

    public void EndDirectiveUpdate()
    {
        int hash = ComputeDirectiveHash();
        if (hash != lastDirectiveHash)
        {
            lastDirectiveHash = hash;
            DirectiveRevision++;
        }
    }

    public float GetTrenchSpeedMult(int factionHqId, int frontId, float centerX, float centerZ)
    {
        if (frontId > 0)
        {
            for (int i = 0; i < fronts.Count; i++)
            {
                TrenchFrontDirective d = fronts[i];
                if (d.FrontId == frontId && (factionHqId == 0 || d.FactionHqId == factionHqId))
                    return d.TrenchSpeedMult;
            }
        }

        if (factionHqId != 0 && fronts.Count > 0)
        {
            float bestSq = 1800f * 1800f;
            float bestMult = 0f;
            for (int i = 0; i < fronts.Count; i++)
            {
                TrenchFrontDirective d = fronts[i];
                if (d.FactionHqId != factionHqId || d.Points == null || d.Points.Length == 0) continue;
                float distSq = MinDistanceSqToPolyline(centerX, centerZ, d.Points);
                if (distSq < bestSq)
                {
                    bestSq = distSq;
                    bestMult = d.TrenchSpeedMult;
                }
            }
            if (bestMult > 0f) return bestMult;
        }

        if (factionHqId != 0 && factionSpeedMults.TryGetValue(factionHqId, out float factionMult))
            return factionMult;

        return GlobalTrenchSpeedMult;
    }

    public bool TryMatchNearestDirective(
        int factionHqId,
        float centerX,
        float centerZ,
        float maxDistanceM,
        out int frontId,
        out int linkId)
    {
        frontId = 0;
        linkId = 0;
        if (factionHqId == 0 || fronts.Count == 0 || maxDistanceM <= 0f) return false;

        float bestSq = maxDistanceM * maxDistanceM;
        bool found = false;
        for (int i = 0; i < fronts.Count; i++)
        {
            TrenchFrontDirective d = fronts[i];
            if (d.FactionHqId != factionHqId || d.Points == null || d.Points.Length == 0) continue;
            float distSq = MinDistanceSqToPolyline(centerX, centerZ, d.Points);
            if (distSq < bestSq)
            {
                bestSq = distSq;
                frontId = d.FrontId;
                linkId = d.LinkId;
                found = true;
            }
        }
        return found;
    }

    public void BeginLivePublish()
    {
        liveLines.Clear();
    }

    public void PublishLiveLine(in TrenchLiveStatus status)
    {
        if (liveLines.Count < MaxLiveLines)
            liveLines.Add(status);
    }

    public void EndLivePublish()
    {
        LiveRevision++;
    }

    public void ClearLiveLines()
    {
        if (liveLines.Count == 0) return;
        liveLines.Clear();
        LiveRevision++;
    }

    public bool TryGetFrontSummary(
        int frontId,
        out byte maxStage,
        out float avgProgress01,
        out int totalDefenders,
        out int lineCount)
    {
        maxStage = 0;
        avgProgress01 = 0f;
        totalDefenders = 0;
        lineCount = 0;
        if (frontId <= 0 || liveLines.Count == 0) return false;

        float sumProgress = 0f;
        for (int i = 0; i < liveLines.Count; i++)
        {
            TrenchLiveStatus s = liveLines[i];
            if (s.FrontId != frontId || s.Overrun) continue;
            if (s.Stage > maxStage) maxStage = s.Stage;
            sumProgress += s.Progress01;
            totalDefenders += s.DefenderCount;
            lineCount++;
        }
        if (lineCount == 0) return false;
        avgProgress01 = sumProgress / lineCount;
        return true;
    }

    public bool TryGetLinkProgress(int linkId, out float progress01, out byte stage)
    {
        progress01 = 0f;
        stage = 0;
        if (linkId <= 0 || liveLines.Count == 0) return false;

        bool found = false;
        for (int i = 0; i < liveLines.Count; i++)
        {
            TrenchLiveStatus s = liveLines[i];
            if (s.LinkId != linkId || s.Overrun) continue;
            if (!found || s.Progress01 > progress01)
            {
                progress01 = s.Progress01;
                stage = s.Stage;
                found = true;
            }
        }
        return found;
    }

    public bool TryGetNearestTrench(
        float x,
        float z,
        float radiusM,
        int ownerHqId,
        out byte maxStage,
        out float progress01,
        out int totalDefenders)
    {
        maxStage = 0;
        progress01 = 0f;
        totalDefenders = 0;
        if (liveLines.Count == 0 || radiusM <= 0f) return false;

        float rSq = radiusM * radiusM;
        bool found = false;
        for (int i = 0; i < liveLines.Count; i++)
        {
            TrenchLiveStatus s = liveLines[i];
            if (s.Overrun) continue;
            if (ownerHqId != 0 && s.OwnerHqId != ownerHqId) continue;
            float dx = s.CenterX - x;
            float dz = s.CenterZ - z;
            if (dx * dx + dz * dz > rSq) continue;
            if (!found || s.Stage > maxStage) maxStage = s.Stage;
            if (!found || s.Progress01 > progress01) progress01 = s.Progress01;
            totalDefenders += s.DefenderCount;
            found = true;
        }
        return found;
    }

    public int CountActiveLines(int ownerHqId = 0)
    {
        int count = 0;
        for (int i = 0; i < liveLines.Count; i++)
        {
            TrenchLiveStatus s = liveLines[i];
            if (s.Overrun) continue;
            if (ownerHqId != 0 && s.OwnerHqId != ownerHqId) continue;
            count++;
        }
        return count;
    }

    public void Reset()
    {
        for (int i = 0; i < fronts.Count; i++)
        {
            fronts[i].OwnerHq = null;
            fronts[i].Points = Array.Empty<WarPoint>();
        }
        fronts.Clear();
        directivePool.Clear();
        factionSpeedMults.Clear();
        liveLines.Clear();
        GlobalTrenchSpeedMult = 1f;
        lastDirectiveHash = 0;
        DirectiveRevision = 0;
        LiveRevision = 0;
    }

    private int ComputeDirectiveHash()
    {
        unchecked
        {
            int h = 17 + fronts.Count * 31;
            for (int i = 0; i < fronts.Count; i++)
            {
                TrenchFrontDirective d = fronts[i];
                h = h * 31 + d.FrontId;
                h = h * 31 + d.LinkId;
                h = h * 31 + d.FactionHqId;
                h = h * 31 + (d.IsFallbackLine ? 1 : 0);
                h = h * 31 + (d.IsPlayerDrawn ? 2 : 0);
                h = h * 31 + (d.HasEngineerSupport ? 4 : 0);
                h = h * 31 + d.Points.Length;
                if (d.Points.Length > 0)
                {
                    WarPoint p0 = d.Points[0];
                    WarPoint p1 = d.Points[d.Points.Length - 1];
                    h = h * 31 + (int)MathF.Round(p0.X * 0.1f);
                    h = h * 31 + (int)MathF.Round(p0.Z * 0.1f);
                    h = h * 31 + (int)MathF.Round(p1.X * 0.1f);
                    h = h * 31 + (int)MathF.Round(p1.Z * 0.1f);
                }
            }
            return h;
        }
    }

    private static float MinDistanceSqToPolyline(float x, float z, WarPoint[] points)
    {
        float bestSq = float.MaxValue;
        for (int i = 0; i < points.Length; i++)
        {
            float dx = points[i].X - x;
            float dz = points[i].Z - z;
            float sq = dx * dx + dz * dz;
            if (sq < bestSq) bestSq = sq;
        }
        return bestSq;
    }

    private static float ClampSpeedMult(float mult) =>
        float.IsFinite(mult) && mult > 0f ? Mathf.Clamp(mult, 0.25f, 4f) : 1f;
}

/// <summary>
/// Zero-alloc static server-side lookup table owned by Theater for brigade-managed ground units:
/// stance, focus target, support anti-hijack membership, general/doctrine combat weighting,
/// direct pathing settle target, and strategic trench directives/readback.
/// Cleared on module teardown and mission reset.
/// </summary>
internal static class GroundControlBridge
{
    public const float FocusTargetOpportunityBoost = 4f;
    public const float AggressiveOpportunityBoost = 1.15f;
    public const float DefensiveGroundCapM = 2500f;
    public const float DefensiveAirCapM = 6000f;
    public const float MinWeightMult = 0.25f;
    public const float MaxWeightMult = 3f;

    private static readonly Dictionary<PersistentID, GroundUnitControlEntry> units =
        new Dictionary<PersistentID, GroundUnitControlEntry>(512);
    private static readonly HashSet<PersistentID> managedSupport = new HashSet<PersistentID>(128);
    private static readonly HashSet<uint> clusteredGroundIds = new HashSet<uint>(512);
    private static readonly List<PersistentID> pruneScratch = new List<PersistentID>(128);
    private static readonly List<PersistentID> wakeScratch = new List<PersistentID>(32);

    internal static readonly TrenchWarDirectiveFeed TrenchDirectives = new TrenchWarDirectiveFeed();

    internal static bool HasAnyControl => units.Count > 0;
    internal static bool HasManagedSupport => managedSupport.Count > 0;
    internal static int ManagedUnitCount => units.Count;

    internal static int FollowerCount
    {
        get
        {
            int count = 0;
            foreach (GroundUnitControlEntry entry in units.Values)
                if ((entry.Flags & GroundLobotomyFlags.IsGroupFollower) != 0)
                    count++;
            return count;
        }
    }

    internal static void SetGroupUnitControl(
        PersistentID id,
        int groupId,
        WarGroupStance stance,
        GroundLobotomyFlags flags,
        float damageWeightMult,
        PersistentID leaderId,
        Vector3 slotWorldTarget,
        float slotUpdatedAt,
        bool isOnBridgeOrRoad,
        bool directWaypointActive,
        Vector3 directDestGlobalPos)
    {
        if (!id.IsValid) return;

        bool suppressSidecar = (flags & GroundLobotomyFlags.SuppressSidecar) != 0;
        var entry = new GroundUnitControlEntry
        {
            GroupId = groupId,
            GroupStance = stance,
            Flags = flags,
            LeaderId = leaderId,
            SlotWorldTarget = slotWorldTarget,
            SlotUpdatedAt = slotUpdatedAt,
            IsOnBridgeOrRoad = isOnBridgeOrRoad,
            ManagedSupport = suppressSidecar,
            DamageWeightMult = NormalizeWeight(damageWeightMult),
            DirectWaypointActive = directWaypointActive,
            DirectDestPos = directDestGlobalPos,
        };
        SetUnitControl(id, in entry);
    }

    internal static void SetUnitControl(PersistentID id, in GroundUnitControlEntry entry)
    {
        if (!id.IsValid) return;

        GroundUnitControlEntry sanitized = entry;
        sanitized.DamageWeightMult = NormalizeWeight(entry.DamageWeightMult);

        bool suppress = sanitized.ManagedSupport || (sanitized.Flags & GroundLobotomyFlags.SuppressSidecar) != 0;
        sanitized.ManagedSupport = suppress;
        if (suppress) sanitized.Flags |= GroundLobotomyFlags.SuppressSidecar;

        units[id] = sanitized;
        if (suppress) managedSupport.Add(id);
        else managedSupport.Remove(id);
    }

    internal static void SetLobotomyFlags(PersistentID id, GroundLobotomyFlags flags)
    {
        if (!id.IsValid) return;
        GroundUnitControlEntry entry = GetOrDefault(id);
        entry.Flags = flags;
        bool suppress = (flags & GroundLobotomyFlags.SuppressSidecar) != 0;
        entry.ManagedSupport = suppress;
        units[id] = entry;
        if (suppress) managedSupport.Add(id);
        else managedSupport.Remove(id);
    }

    internal static void SetFollowerSlot(
        PersistentID id,
        PersistentID leaderId,
        Vector3 slotWorldTarget,
        float now,
        bool isOnBridgeOrRoad)
    {
        if (!id.IsValid || !units.TryGetValue(id, out GroundUnitControlEntry entry)) return;
        entry.LeaderId = leaderId;
        entry.SlotWorldTarget = slotWorldTarget;
        entry.SlotUpdatedAt = now;
        entry.IsOnBridgeOrRoad = isOnBridgeOrRoad;
        units[id] = entry;
    }

    private static readonly AccessTools.FieldRef<object, bool> TargetDetectorActivatedRef =
        Reflect.FieldRef<bool>(typeof(TargetDetector), "activated");

    internal static bool TryWakeUnit(PersistentID id, bool clearHoldPosition = false)
    {
        if (!id.IsValid) return false;

        bool woke = false;
        if (units.TryGetValue(id, out GroundUnitControlEntry entry) &&
            (entry.Flags & GroundLobotomyFlags.SettledHold) != 0)
        {
            entry.Flags &= ~GroundLobotomyFlags.SettledHold;
            units[id] = entry;
            woke = true;
        }

        if (GameAccess.IsServer() &&
            UnitRegistry.TryGetUnit(id, out Unit unit) &&
            unit != null && !unit.disabled &&
            unit is GroundVehicle gv)
        {
            if (gv.JobFields.IsCreated)
            {
                ref GroundVehicleFields fields = ref gv.JobFields.Ref();
                if (!fields.monoBehaviourEnabled)
                {
                    fields.monoBehaviourEnabled = true;
                    woke = true;
                }
            }

            gv.resetStationary = true;

            if (clearHoldPosition && gv.GetHoldPosition())
                gv.SetHoldPosition(false);

            if (clearHoldPosition)
            {
                TargetDetector detector = gv.GetComponent<TargetDetector>();
                if (detector != null && TargetDetectorActivatedRef != null)
                    TargetDetectorActivatedRef(detector) = true;
            }
        }

        return woke;
    }

    internal static void WakeAndRelease(PersistentID id)
    {
        if (!id.IsValid) return;
        TryWakeUnit(id, clearHoldPosition: true);
        units.Remove(id);
        managedSupport.Remove(id);
    }

    internal static void WakeGroup(int groupId, bool clearHoldPosition = false)
    {
        if (groupId <= 0 || units.Count == 0) return;

        wakeScratch.Clear();
        foreach (KeyValuePair<PersistentID, GroundUnitControlEntry> kv in units)
        {
            if (kv.Value.GroupId == groupId)
                wakeScratch.Add(kv.Key);
        }

        for (int i = 0; i < wakeScratch.Count; i++)
            TryWakeUnit(wakeScratch[i], clearHoldPosition);
        wakeScratch.Clear();
    }

    internal static void SetClusteredGroundUnits(IReadOnlyList<WarGroupView> groups)
    {
        clusteredGroundIds.Clear();
        if (groups == null) return;
        for (int i = 0; i < groups.Count; i++)
        {
            int[] unitIds = groups[i].UnitIds;
            if (unitIds == null || unitIds.Length == 0) continue;
            for (int j = 0; j < unitIds.Length; j++)
            {
                int raw = unitIds[j];
                if (raw > 0) clusteredGroundIds.Add((uint)raw);
            }
        }
    }

    internal static void SetClusteredGroundUnitIds(IReadOnlyCollection<int> unitIds)
    {
        clusteredGroundIds.Clear();
        if (unitIds == null) return;
        foreach (int raw in unitIds)
            if (raw > 0) clusteredGroundIds.Add((uint)raw);
    }

    internal static bool IsClusteredGroundUnit(uint persistentId) =>
        persistentId != 0u && clusteredGroundIds.Count > 0 &&
        !UnitControlState.IsUnitPossessed(new PersistentID { Id = persistentId }) &&
        clusteredGroundIds.Contains(persistentId);

    internal static bool IsClusteredGroundUnit(PersistentID id) =>
        id.IsValid && IsClusteredGroundUnit(id.Id);

    internal static void SetManagedSupport(PersistentID id, bool isManaged)
    {
        if (!id.IsValid) return;
        GroundUnitControlEntry entry = GetOrDefault(id);
        entry.ManagedSupport = isManaged;
        if (isManaged) entry.Flags |= GroundLobotomyFlags.SuppressSidecar;
        else entry.Flags &= ~GroundLobotomyFlags.SuppressSidecar;
        units[id] = entry;
        if (isManaged) managedSupport.Add(id);
        else managedSupport.Remove(id);
    }

    internal static void SetDirectDest(PersistentID id, GlobalPosition globalDest) =>
        SetDirectDest(id, globalDest.AsVector3());

    internal static void SetDirectDest(PersistentID id, Vector3 globalDest)
    {
        if (!id.IsValid) return;
        GroundUnitControlEntry entry = GetOrDefault(id);
        entry.DirectWaypointActive = true;
        entry.DirectDestPos = globalDest;
        units[id] = entry;
    }

    internal static void ClearDirectDest(PersistentID id)
    {
        if (!id.IsValid || !units.TryGetValue(id, out GroundUnitControlEntry entry)) return;
        if (!entry.DirectWaypointActive) return;
        entry.DirectWaypointActive = false;
        entry.DirectDestPos = Vector3.zero;
        units[id] = entry;
    }

    internal static void RemoveUnit(PersistentID id)
    {
        if (!id.IsValid) return;
        units.Remove(id);
        managedSupport.Remove(id);
    }

    internal static void PruneMissing(HashSet<PersistentID> activeIds)
    {
        if (units.Count == 0) return;
        if (activeIds == null || activeIds.Count == 0)
        {
            units.Clear();
            managedSupport.Clear();
            return;
        }

        pruneScratch.Clear();
        foreach (PersistentID id in units.Keys)
            if (!activeIds.Contains(id))
                pruneScratch.Add(id);

        for (int i = 0; i < pruneScratch.Count; i++)
        {
            PersistentID id = pruneScratch[i];
            units.Remove(id);
            managedSupport.Remove(id);
        }
        pruneScratch.Clear();
    }

    internal static bool TryGetControl(PersistentID id, out GroundUnitControlEntry entry)
    {
        if (!id.IsValid || units.Count == 0 || UnitLobotomyRuntime.IsPossessedFast(id))
        {
            entry = default;
            return false;
        }
        return units.TryGetValue(id, out entry);
    }

    internal static bool TryGetDirectDest(PersistentID id, out Vector3 dest)
    {
        if (id.IsValid && units.Count > 0 && !UnitLobotomyRuntime.IsPossessedFast(id) &&
            units.TryGetValue(id, out GroundUnitControlEntry entry) &&
            entry.DirectWaypointActive)
        {
            dest = entry.DirectDestPos;
            return true;
        }
        dest = default;
        return false;
    }

    internal static bool IsManagedSupport(PersistentID id) =>
        id.IsValid && managedSupport.Count > 0 && !UnitLobotomyRuntime.IsPossessedFast(id) && managedSupport.Contains(id);

    internal static float DefensiveCapFor(Unit targetCandidate, float weaponMaxRange)
    {
        if (targetCandidate is Aircraft)
        {
            float scaled = weaponMaxRange > 0f ? weaponMaxRange * 0.6f : DefensiveAirCapM;
            return Mathf.Clamp(scaled, 1500f, DefensiveAirCapM);
        }

        float groundScaled = weaponMaxRange > 0f ? weaponMaxRange * 0.6f : DefensiveGroundCapM;
        return Mathf.Clamp(groundScaled, 800f, DefensiveGroundCapM);
    }

    internal static float GetOpportunityScale(Unit analyzer, TrackingInfo trackingInfo)
    {
        if (analyzer == null || !analyzer.persistentID.IsValid || units.Count == 0 ||
            UnitLobotomyRuntime.IsPossessedFast(analyzer.persistentID)) return 1f;
        if (!units.TryGetValue(analyzer.persistentID, out GroundUnitControlEntry entry)) return 1f;
        if (entry.GroupStance == WarGroupStance.HoldFire) return 0f;

        float scale = NormalizeWeight(entry.DamageWeightMult);
        if (entry.GroupStance == WarGroupStance.Aggressive)
            return scale * AggressiveOpportunityBoost;

        if (entry.GroupStance == WarGroupStance.Defensive && trackingInfo != null)
        {
            if (trackingInfo.TryGetUnit(out Unit candidate) && candidate != null)
            {
                if (candidate is Missile) return scale;
                float cap = candidate is Aircraft ? DefensiveAirCapM : DefensiveGroundCapM;
                if (!FastMath.InRange(analyzer.GlobalPosition(), trackingInfo.lastKnownPosition, cap))
                    return 0f;
            }
            else if (!FastMath.InRange(analyzer.GlobalPosition(), trackingInfo.lastKnownPosition, DefensiveGroundCapM))
            {
                return 0f;
            }
        }

        return scale;
    }

    internal static void Reset()
    {
        units.Clear();
        managedSupport.Clear();
        clusteredGroundIds.Clear();
        pruneScratch.Clear();
        wakeScratch.Clear();
        TrenchDirectives.Reset();
    }

    private static GroundUnitControlEntry GetOrDefault(PersistentID id)
    {
        if (units.TryGetValue(id, out GroundUnitControlEntry existing)) return existing;
        return new GroundUnitControlEntry
        {
            GroupStance = WarGroupStance.Balanced,
            DamageWeightMult = 1f,
        };
    }

    private static float NormalizeWeight(float weight) =>
        float.IsFinite(weight) && weight > 0f ? Mathf.Clamp(weight, MinWeightMult, MaxWeightMult) : 1f;
}
