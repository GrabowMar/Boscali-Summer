using UnityEngine;
using System;
using System.Collections.Generic;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Theater.Runtime;

internal static class LandingZoneReach
{
    public const float GliderRatio = 15f;
    public const float GliderMax = 45000f;

    public static float Halo(float heightAboveZone) =>
        heightAboveZone < HaloGlidePlan.LowDropHeight
            ? HaloGlidePlan.CanopyRun * 2f
            : HaloGlidePlan.GlideRatio * Mathf.Max(0f, heightAboveZone - HaloGlidePlan.PullHeight) + HaloGlidePlan.CanopyRun;

    public static float Glider(float heightAboveZone) =>
        Mathf.Clamp(GliderRatio * Mathf.Max(0f, heightAboveZone), 0f, GliderMax);

    public static bool InWindow(float flatDistance, float reach) => flatDistance <= reach;
}

internal static class TroopDeploymentMath
{
    public const int DefaultSquadSize = 8;

    public static int ComputeDropSize(int ammo, int desiredPerDeploy)
    {
        int desired = Math.Max(1, desiredPerDeploy);
        int available = Math.Max(0, ammo);
        return Math.Min(desired, available);
    }

    public static int ComputeTier(int totalTroops)
    {
        if (totalTroops >= 32) return 4;
        if (totalTroops >= 24) return 3;
        if (totalTroops >= 16) return 2;
        return 1;
    }
}

internal static class UrbanRuinMath
{
    public const int StageIntact = 0;
    public const int StageScarred = 1;
    public const int StageRavaged = 2;

    public const float ScarredAt = 0.35f;
    public const float RavagedAt = 0.75f;

    public static int DamageStage(float damageFraction)
    {
        if (damageFraction >= RavagedAt) return StageRavaged;
        if (damageFraction >= ScarredAt) return StageScarred;
        return StageIntact;
    }

    public static float DamageFraction(float maxHp, float currentHp)
    {
        if (maxHp <= 0f) return 0f;
        return Math.Clamp(1f - currentHp / maxHp, 0f, 1f);
    }
}

internal static class GarrisonOccupancy
{
    private static readonly Dictionary<GameObject, FactionHQ> owners = new Dictionary<GameObject, FactionHQ>();

    public static void Set(GameObject shell, FactionHQ owner)
    {
        if (shell == null) return;
        if (owner != null) owners[shell] = owner;
        else owners.Remove(shell);
    }

    public static bool IsOccupied(GameObject shell) => shell != null && owners.ContainsKey(shell);

    public static void Clear(GameObject shell, FactionHQ owner)
    {
        if (ReferenceEquals(shell, null)) return;
        if (owners.TryGetValue(shell, out FactionHQ current) && (owner == null || current == owner))
            owners.Remove(shell);
    }

    public static void Reset() => owners.Clear();
}

internal sealed class HoverHold : MonoBehaviour
{
    private const float Stiffness = 0.8f;
    private const float Damping = 1.6f;
    private const float MaxAcceleration = 4f;
    private const float StickRelease = 0.15f;

    private Aircraft aircraft;
    private GlobalPosition hold;
    private float until, throttle;

    public static void Engage(Aircraft aircraft, float seconds)
    {
        if (aircraft == null || aircraft.rb == null || !GameManager.GetLocalAircraft(out Aircraft local) || local != aircraft) return;
        if (!aircraft.TryGetComponent<HoverHold>(out var h)) h = aircraft.gameObject.AddComponent<HoverHold>();
        h.aircraft = aircraft;
        h.hold = aircraft.rb.position.ToGlobalPosition();
        h.until = Time.time + seconds;
        h.throttle = aircraft.GetInputs()?.throttle ?? 0f;
        Plugin.Logger.LogInfo($"[Air Assault] Hover hold engaged for {seconds:0} s; any stick or collective input releases it.");
    }

    private void FixedUpdate()
    {
        if (aircraft == null || aircraft.disabled || aircraft.rb == null || Time.time > until)
        {
            Destroy(this);
            return;
        }
        ControlInputs inputs = aircraft.GetInputs();
        if (inputs != null && (Mathf.Abs(inputs.pitch) > StickRelease || Mathf.Abs(inputs.roll) > StickRelease ||
            Mathf.Abs(inputs.throttle - throttle) > StickRelease))
        {
            Plugin.Logger.LogInfo("[Air Assault] Hover hold released by the pilot.");
            Destroy(this);
            return;
        }
        Rigidbody rb = aircraft.rb;
        Vector3 push = (hold.ToLocalPosition() - rb.position) * Stiffness - rb.linearVelocity * Damping;
        rb.AddForce(Vector3.ClampMagnitude(push, MaxAcceleration), ForceMode.Acceleration);
    }
}

internal static class StrongpointHitPolicy
{
    internal const float BaseHitPoints = 100f;

    internal const float MinHealthMultiplier = 2.5f;
    internal const float MaxHealthMultiplier = 4.5f;
    internal const float AreaScale = 1500f;

    internal const float CarrierFloor = 5f;

    internal static float HealthMultiplier(float roofArea)
    {
        if (roofArea <= 0f) return MinHealthMultiplier;
        float t = Math.Clamp(roofArea / AreaScale, 0f, 1f);
        return MinHealthMultiplier + (MaxHealthMultiplier - MinHealthMultiplier) * t;
    }

    internal static float StrongpointHitPoints(float baseHp, float roofArea)
    {
        float hp = baseHp > 0f ? baseHp : BaseHitPoints;
        return Math.Max(hp, hp * HealthMultiplier(roofArea));
    }

    internal static float RestoreHitPoints(float currentHp, float maxStrongpointHp, float baseHp)
    {
        float targetMax = baseHp > 0f ? baseHp : BaseHitPoints;
        if (maxStrongpointHp <= 0f) return Math.Clamp(currentHp, 1f, targetMax);
        float scaled = currentHp * (targetMax / maxStrongpointHp);
        return Math.Clamp(scaled, 1f, targetMax);
    }

    internal static float DamageFraction(float currentHp, float maxHp) =>
        maxHp <= 0f ? 1f : Math.Clamp(1f - currentHp / maxHp, 0f, 1f);

    internal static float Fraction(float damage, float structure) =>
        structure <= 0f ? 1f : Math.Clamp(damage / structure, 0f, 1f);

    internal static float CarrierHitPoints(float fraction) =>
        Math.Max(CarrierFloor, BaseHitPoints * (1f - Math.Clamp(fraction, 0f, 1f)));

    internal static int DugoutStage(float hitPoints) =>
        hitPoints > 75f ? 0 : hitPoints > 50f ? 1 : hitPoints > 25f ? 2 : 3;
}

/// <summary>
/// Rules for which gun a rooftop garrison slot gets (MG, ATGM, 23mm or MANPADS) by city tier and zone, and which type of
/// infantry camp a spot on the map yields; no game types.
/// </summary>
internal static class GarrisonComposition
{
    public const int HeavyTier = 3;
    public const int HeavySlot = 0;
    public const int HeavyDefinition = 2;
    public const int ManpadsTier = 2;
    public const int ManpadsSlot = 2;
    public const int ManpadsDefinition = 3;
    public const int EncampmentTypes = 3;
    public const float EncampmentCellMeters = 16f;

    public static int ZoneSeed(string zone) => (int)(Deterministic.HashString(zone) % 3);

    public static int DefinitionIndex(int slot, int seed, int tier, int count)
    {
        if (count <= 0) return 0;
        // Curated urban combined-arms mix when MANPADS (index 3) is available:
        // slot 0 = 23mm SPAAG, slot 1 = ATGM overwatch, slot 2 = 1 rooftop MANPADS in Cities/Metros (tier >= 2).
        if (count > ManpadsDefinition)
        {
            if (tier >= ManpadsTier)
            {
                if (slot == HeavySlot) return HeavyDefinition;
                if (slot == 1) return 1;
                if (slot == ManpadsSlot) return ManpadsDefinition;
            }
            int baseCount = ManpadsDefinition;
            int baseRot = (slot + seed) % baseCount;
            if (baseRot < 0) baseRot += baseCount;
            return baseRot;
        }
        if (tier >= HeavyTier && slot == HeavySlot && count > HeavyDefinition) return HeavyDefinition;
        int rotated = (slot + seed) % count;
        if (rotated < 0) rotated += count;
        return rotated;
    }

    public static int EncampmentTypeIndex(float x, float z)
    {
        int cx = (int)Math.Floor(x / EncampmentCellMeters);
        int cz = (int)Math.Floor(z / EncampmentCellMeters);
        return (int)(Deterministic.Hash(cx, cz, 11) % (uint)EncampmentTypes);
    }
}
