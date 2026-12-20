using System.Collections.Generic;
using BoscaliSummer.Features.Wing.Domain.UnitControl;

namespace BoscaliSummer.Features.Wing.Runtime.UnitControl;

/// <summary>
/// Manages direct control of friendly armed or radar-equipped static <see cref="Building"/> emplacements
/// (static SAM batteries, coastal batteries, CIWS bunkers, radar sites).
/// Weapon/turret/radar/fire-control execution is handled uniformly by <see cref="TurretWeaponController"/>.
/// </summary>
internal sealed class EmplacementDriver
{
    private readonly Dictionary<uint, Building> sessions = new Dictionary<uint, Building>(8);
    private readonly List<uint> scratchDead = new List<uint>(4);

    public int ActiveCount => sessions.Count;

    public void CopyControlledUnitIds(List<uint> into)
    {
        if (into == null) return;
        foreach (uint id in sessions.Keys) into.Add(id);
    }

    public static bool IsEligibleEmplacement(Building building)
    {
        if (building == null || building.disabled)
            return false;

        if (building.weaponStations != null && building.weaponStations.Count > 0)
            return true;

        return building.radar != null;
    }

    public bool IsControlled(Building building) =>
        building != null && building.persistentID.IsValid && sessions.ContainsKey(building.persistentID.Id);

    public bool IsControlledId(uint unitId) => unitId != 0u && sessions.ContainsKey(unitId);

    public bool Begin(Building building)
    {
        if (!IsEligibleEmplacement(building) || !building.persistentID.IsValid)
            return false;

        sessions[building.persistentID.Id] = building;
        return true;
    }

    public void End(uint unitId)
    {
        sessions.Remove(unitId);
    }

    public void PruneInvalid()
    {
        if (sessions.Count == 0) return;
        scratchDead.Clear();
        foreach (KeyValuePair<uint, Building> kv in sessions)
        {
            if (kv.Value == null || kv.Value.disabled)
                scratchDead.Add(kv.Key);
        }
        for (int i = 0; i < scratchDead.Count; i++)
            sessions.Remove(scratchDead[i]);
    }

    public void FillTelemetry(uint unitId, UnitHudSnapshot snap)
    {
        if (!sessions.ContainsKey(unitId)) return;
        snap.SpeedMps = 0f;
        snap.MaxSpeedMps = 0f;
        snap.CanDeploy = false;
        snap.IsDeployed = true;
    }

    public void Clear()
    {
        sessions.Clear();
        scratchDead.Clear();
    }
}
