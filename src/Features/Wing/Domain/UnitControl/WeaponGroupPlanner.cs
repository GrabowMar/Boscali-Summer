using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Features.Wing.Domain.UnitControl;

internal enum StationControlMode : byte
{
    PlayerControlled = 0,
    AutonomousDefenseOnly = 1,
    AutonomousEngage = 2,
    HoldFire = 3,
}

/// <summary>
/// Pure-domain descriptor extracted from one Nuclear Option <c>WeaponStation</c> and its parent <c>Turret</c> (if any).
/// </summary>
internal readonly struct WeaponStationDescriptor
{
    public readonly int StationIndex;
    public readonly string WeaponKey;
    public readonly string DisplayName;
    public readonly WeaponGroupCategory Category;
    public readonly bool IsTurret;
    public readonly bool IsDefensivePd;
    public readonly bool FiresWithoutAiming;
    public readonly bool RequiresRadar;
    public readonly float FireIntervalSeconds;
    public readonly float MaxRangeMeters;
    public readonly bool SupportsIndirectFire;

    public WeaponStationDescriptor(
        int stationIndex,
        string weaponKey,
        string displayName,
        WeaponGroupCategory category,
        bool isTurret,
        bool isDefensivePd,
        bool firesWithoutAiming,
        bool requiresRadar,
        float fireIntervalSeconds,
        float maxRangeMeters,
        bool supportsIndirectFire)
    {
        StationIndex = stationIndex;
        WeaponKey = weaponKey ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        Category = category;
        IsTurret = isTurret;
        IsDefensivePd = isDefensivePd;
        FiresWithoutAiming = firesWithoutAiming;
        RequiresRadar = requiresRadar;
        FireIntervalSeconds = fireIntervalSeconds;
        MaxRangeMeters = maxRangeMeters;
        SupportsIndirectFire = supportsIndirectFire;
    }
}

/// <summary>
/// Logical player-selectable weapon group aggregating identical stations (e.g., 2x 127mm turrets or 16x VLS cells).
/// </summary>
internal sealed class WeaponGroup
{
    public readonly int GroupIndex;
    public readonly string WeaponKey;
    public readonly string BaseDisplayName;
    public readonly string DisplayName;
    public readonly WeaponGroupCategory Category;
    public readonly bool IsDefensivePd;
    public readonly bool IsTurretGroup;
    public readonly bool FiresWithoutAiming;
    public readonly bool RequiresRadar;
    public readonly bool SupportsIndirectFire;
    public readonly float RippleIntervalSeconds;
    public readonly float MaxRangeMeters;
    public readonly int[] StationIndices;

    public WeaponGroup(
        int groupIndex,
        string weaponKey,
        string baseDisplayName,
        WeaponGroupCategory category,
        bool isDefensivePd,
        bool isTurretGroup,
        bool firesWithoutAiming,
        bool requiresRadar,
        bool supportsIndirectFire,
        float rippleIntervalSeconds,
        float maxRangeMeters,
        int[] stationIndices)
    {
        GroupIndex = groupIndex;
        WeaponKey = weaponKey ?? string.Empty;
        BaseDisplayName = string.IsNullOrWhiteSpace(baseDisplayName) ? WeaponKey : baseDisplayName.Trim();
        StationIndices = stationIndices ?? Array.Empty<int>();
        DisplayName = StationIndices.Length > 1
            ? BaseDisplayName + " x" + StationIndices.Length.ToString(CultureInfo.InvariantCulture)
            : BaseDisplayName;
        Category = category;
        IsDefensivePd = isDefensivePd;
        IsTurretGroup = isTurretGroup;
        FiresWithoutAiming = firesWithoutAiming;
        RequiresRadar = requiresRadar;
        SupportsIndirectFire = supportsIndirectFire;
        RippleIntervalSeconds = rippleIntervalSeconds;
        MaxRangeMeters = maxRangeMeters;
    }

    public bool ContainsStation(int stationIndex)
    {
        for (int i = 0; i < StationIndices.Length; i++)
        {
            if (StationIndices[i] == stationIndex)
                return true;
        }
        return false;
    }
}

internal struct RippleFireState
{
    public int NextCursor;
    public float NextAllowedFireTime;

    public void Reset()
    {
        NextCursor = 0;
        NextAllowedFireTime = 0f;
    }
}

/// <summary>
/// Groups unit weapon stations into player-friendly slots, schedules multi-cell VLS/SAM ripple fire,
/// and resolves per-station AI autonomy (<see cref="StationControlMode"/>).
/// </summary>
internal static class WeaponGroupPlanner
{
    public const float DefaultMissileRippleSeconds = 0.40f;
    public const float DefaultRocketRippleSeconds = 0.25f;
    public const float DefaultArtilleryRippleSeconds = 0.20f;

    /// <summary>
    /// Groups stations by <c>(WeaponKey, Category, IsDefensivePd)</c> preserving discovery order.
    /// </summary>
    public static List<WeaponGroup> BuildGroups(IReadOnlyList<WeaponStationDescriptor> stations)
    {
        var result = new List<WeaponGroup>();
        if (stations == null || stations.Count == 0)
            return result;

        var buckets = new List<List<WeaponStationDescriptor>>();

        for (int i = 0; i < stations.Count; i++)
        {
            WeaponStationDescriptor desc = stations[i];
            int matchBucket = -1;
            for (int b = 0; b < buckets.Count; b++)
            {
                WeaponStationDescriptor head = buckets[b][0];
                if (head.Category == desc.Category &&
                    head.IsDefensivePd == desc.IsDefensivePd &&
                    string.Equals(head.WeaponKey, desc.WeaponKey, StringComparison.OrdinalIgnoreCase))
                {
                    matchBucket = b;
                    break;
                }
            }

            if (matchBucket >= 0)
            {
                buckets[matchBucket].Add(desc);
            }
            else
            {
                buckets.Add(new List<WeaponStationDescriptor> { desc });
            }
        }

        for (int b = 0; b < buckets.Count; b++)
        {
            List<WeaponStationDescriptor> items = buckets[b];
            WeaponStationDescriptor first = items[0];
            int[] indices = new int[items.Count];
            bool anyTurret = false;
            bool allFireWithoutAiming = true;
            bool anyRadar = false;
            bool anyIndirect = false;
            float maxRange = 0f;

            for (int k = 0; k < items.Count; k++)
            {
                WeaponStationDescriptor item = items[k];
                indices[k] = item.StationIndex;
                if (item.IsTurret) anyTurret = true;
                if (!item.FiresWithoutAiming) allFireWithoutAiming = false;
                if (item.RequiresRadar) anyRadar = true;
                if (item.SupportsIndirectFire) anyIndirect = true;
                if (item.MaxRangeMeters > maxRange) maxRange = item.MaxRangeMeters;
            }

            float ripple = DefaultRippleInterval(first.Category, items.Count, first.FireIntervalSeconds);
            result.Add(new WeaponGroup(
                b,
                first.WeaponKey,
                first.DisplayName,
                first.Category,
                first.IsDefensivePd,
                anyTurret,
                allFireWithoutAiming,
                anyRadar,
                anyIndirect,
                ripple,
                maxRange,
                indices));
        }

        return result;
    }

    public static float DefaultRippleInterval(WeaponGroupCategory category, int stationCount, float stationFireInterval = 0f)
    {
        if (stationCount <= 1) return 0f;
        return category switch
        {
            WeaponGroupCategory.Missile => DefaultMissileRippleSeconds,
            WeaponGroupCategory.Rocket => MathF.Max(DefaultRocketRippleSeconds, stationFireInterval * 0.5f),
            WeaponGroupCategory.Artillery => DefaultArtilleryRippleSeconds,
            _ => 0f,
        };
    }

    /// <summary>
    /// Picks the best default group index when entering a unit (prefers primary offensive weapon over defensive PD).
    /// Returns -1 if there are no groups.
    /// </summary>
    public static int PickDefaultGroupIndex(IReadOnlyList<WeaponGroup> groups)
    {
        if (groups == null || groups.Count == 0) return -1;
        for (int i = 0; i < groups.Count; i++)
        {
            if (!groups[i].IsDefensivePd)
                return i;
        }
        return 0;
    }

    /// <summary>
    /// Resolves whether a given weapon station is player-controlled, autonomous PD, autonomous engage, or hold-fire.
    /// </summary>
    public static StationControlMode ResolveStationControl(
        bool isInSelectedGroup,
        bool isDefensivePd,
        bool isTurret,
        bool autonomousPdEnabled,
        TurretAiStance unselectedStance)
    {
        if (isInSelectedGroup)
            return StationControlMode.PlayerControlled;

        if (isDefensivePd && autonomousPdEnabled)
            return StationControlMode.AutonomousDefenseOnly;

        if (!isTurret)
        {
            return unselectedStance switch
            {
                TurretAiStance.Engage => StationControlMode.AutonomousEngage,
                TurretAiStance.Defense when isDefensivePd => StationControlMode.AutonomousDefenseOnly,
                _ => StationControlMode.HoldFire,
            };
        }

        return unselectedStance switch
        {
            TurretAiStance.Engage => StationControlMode.AutonomousEngage,
            TurretAiStance.Defense => StationControlMode.AutonomousDefenseOnly,
            _ => StationControlMode.HoldFire,
        };
    }

    /// <summary>
    /// Resolves <see cref="StationControlMode"/> for <paramref name="stationIndex"/> from built weapon groups.
    /// </summary>
    public static StationControlMode ResolveStationControl(
        int stationIndex,
        IReadOnlyList<WeaponGroup> groups,
        int selectedGroupIndex,
        bool autonomousPdEnabled,
        TurretAiStance unselectedStance)
    {
        if (groups == null) return StationControlMode.HoldFire;

        for (int g = 0; g < groups.Count; g++)
        {
            WeaponGroup group = groups[g];
            if (!group.ContainsStation(stationIndex))
                continue;

            bool isSelected = selectedGroupIndex >= 0 && g == selectedGroupIndex;
            return ResolveStationControl(
                isSelected,
                group.IsDefensivePd,
                group.IsTurretGroup,
                autonomousPdEnabled,
                unselectedStance);
        }

        return StationControlMode.HoldFire;
    }

    /// <summary>
    /// Populates <paramref name="stationsToFireOut"/> with the station indices that should fire on this tick.
    /// Zero allocations: reuses caller's list.
    /// </summary>
    public static int ScheduleFire(
        WeaponGroup group,
        ref RippleFireState state,
        float now,
        bool fireHeld,
        bool rippleEnabled,
        Func<int, bool> isStationReady,
        List<int> stationsToFireOut)
    {
        if (stationsToFireOut == null)
            return 0;

        stationsToFireOut.Clear();
        if (!fireHeld || group == null || group.StationIndices.Length == 0 || isStationReady == null)
            return 0;

        int[] indices = group.StationIndices;
        bool useRipple = rippleEnabled && group.RippleIntervalSeconds > 0f && indices.Length > 1;

        if (!useRipple)
        {
            for (int i = 0; i < indices.Length; i++)
            {
                if (isStationReady(indices[i]))
                    stationsToFireOut.Add(indices[i]);
            }
            return stationsToFireOut.Count;
        }

        if (now < state.NextAllowedFireTime)
            return 0;

        int len = indices.Length;
        int start = ((state.NextCursor % len) + len) % len;
        for (int offset = 0; offset < len; offset++)
        {
            int idx = (start + offset) % len;
            int stationIndex = indices[idx];
            if (isStationReady(stationIndex))
            {
                stationsToFireOut.Add(stationIndex);
                state.NextCursor = (idx + 1) % len;
                state.NextAllowedFireTime = now + group.RippleIntervalSeconds;
                return 1;
            }
        }

        return 0;
    }
}
