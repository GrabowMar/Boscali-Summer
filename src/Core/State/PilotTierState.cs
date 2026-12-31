using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.State;

/// <summary>An AI pilot: how good they are, and what they are doing about whoever is shooting at them.</summary>
internal sealed class TierPilot
{
    public PilotTier Tier;
    /// <summary>Has a tier whatever the switches say; the others only while "AI air survival" is on.</summary>
    public bool Always;

    /// <summary>Flying a defence right now, against a missile or against guns.</summary>
    public bool Evading;
    public EvadeOrder Order;
    public float HeightBefore;
    /// <summary>The height last worked out while going down for a missile, and when it may be refreshed.</summary>
    public float? LowHeight;
    public float NextLowHeightAt;
    public GlobalPosition Home;

    public Missile Threat;
    public WingMissileSeeker Seeker;
    public bool Dodging;
    public float WarnedAt = -1f, SeenAt;
    /// <summary>The countermeasure station that works on <see cref="Threat"/>; null when the aircraft has none.</summary>
    public byte? Station;
    public FlarePacer Flares;

    public float NextHideAt;
    public bool Hiding;
    public GlobalPosition HideAt;

    public Aircraft Gunner;
    public float NextLookAt, NextJinkAt, Climb;
}

/// <summary>
/// Which tier flies each AI aircraft, on the host. The wing, the ace hunts and the war's air packages say who their
/// pilots are; every other AI pilot is given a tier the first time one is asked for.
/// </summary>
internal static class PilotTierState
{
    private const int PruneAt = 256;

    private static readonly Dictionary<PersistentID, TierPilot> pilots = new Dictionary<PersistentID, TierPilot>(64);
    private static readonly List<PersistentID> gone = new List<PersistentID>(64);
    private static float nextCheck;
    private static int nextPruneAt = PruneAt;
    private static bool everyone;

    public static bool Any => pilots.Count > 0;

    public static void Set(Aircraft aircraft, PilotTier tier, bool always = true)
    {
        if (aircraft == null || !aircraft.persistentID.IsValid) return;
        TierPilot p = Entry(aircraft.persistentID);
        p.Tier = tier;
        p.Always |= always;
    }

    /// <summary>The pilot of an AI aircraft, or null when it flies as the game made it.</summary>
    public static TierPilot Of(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.Player != null || !aircraft.persistentID.IsValid) return null;
        bool known = pilots.TryGetValue(aircraft.persistentID, out TierPilot p);
        if (known && p.Always) return p;
        if (!Everyone()) return null;
        if (known) return p;
        p = Entry(aircraft.persistentID);
        p.Tier = PilotTiers.Roll(aircraft.persistentID.Id, leader: false, aircraft.skill);
        return p;
    }

    public static void ResetForScene()
    {
        pilots.Clear();
        gone.Clear();
        nextCheck = 0f;
        nextPruneAt = PruneAt;
        everyone = false;
    }

    public static void ClearBindings() => ResetForScene();

    private static TierPilot Entry(PersistentID id)
    {
        if (pilots.TryGetValue(id, out TierPilot p)) return p;
        if (pilots.Count >= nextPruneAt) Prune();
        return pilots[id] = new TierPilot();
    }

    private static void Prune()
    {
        gone.Clear();
        foreach (PersistentID id in pilots.Keys)
            if (!UnitRegistry.TryGetUnit(id, out Unit unit) || unit == null || unit.disabled) gone.Add(id);
        for (int i = 0; i < gone.Count; i++) pilots.Remove(gone[i]);
        nextPruneAt = System.Math.Max(PruneAt, pilots.Count + 64);
    }

    private static bool Everyone()
    {
        float now = Time.timeSinceLevelLoad;
        if (now < nextCheck && now > nextCheck - 2f) return everyone;
        nextCheck = now + 1f;
        return everyone = MissionProfile.AllowsModule("air-survival");
    }
}
