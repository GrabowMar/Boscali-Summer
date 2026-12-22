using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

/// <summary>
/// AI aircraft nobody sent, from the game's own airbases or placed by the mission, join up into flights of up to four
/// and fight like the war's packages. With nothing left to do a flight breaks up, and the game takes its aircraft home.
/// </summary>
internal sealed partial class TheaterAirDirector
{
    private const int FullFlight = 4;
    private const float GatherSeconds = 5f, WorkSeconds = 10f, JetGatherM = 25000f, HeloGatherM = 8000f;
    private const float SpeedMatch = 1.7f, StrayMinAltitudeM = 15f, StrayMinFuel = 0.35f;

    private readonly List<Aircraft> strays = new List<Aircraft>(32);
    private float nextGatherAt;

    private void GatherStrays(float now)
    {
        if (now < nextGatherAt) return;
        nextGatherAt = now + GatherSeconds;
        if (!IsEnabled || !MissionProfile.AllowsModule("air-survival")) return;

        foreach (Aircraft a in UnitRegistry.allAircraft)
            if (IsStray(a) && !JoinsFlight(a)) strays.Add(a);
        for (int i = 0; i < strays.Count; i++)
        {
            RuntimePackage flight = null;
            for (int k = i + 1; k < strays.Count && (flight == null || flight.Ships.Count < FullFlight); k++)
            {
                if (!FliesWith(strays[i], strays[k])) continue;
                flight ??= NewFlight(strays[i], now);
                if (flight == null) break;
                Enlist(flight, strays[k]);
                strays.RemoveAt(k--);
            }
        }
        strays.Clear();
    }

    /// <summary>Only what the game itself sends up or the mission placed: the mod's own drones, aces and bosses have their own ideas.</summary>
    private bool IsStray(Aircraft a) =>
        !IsExcludedAircraft(a) && a.NetworkHQ != null && !packageByUnit.ContainsKey(a.persistentID) && InCombatState(a) &&
        (a.NetworkspawningHangar != null || a.SavedUnit != null) && PilotTierState.Of(a) is { Always: false } &&
        !WingRosterState.IsTaskExcluded(a.persistentID.GetHashCode()) && a.radarAlt > StrayMinAltitudeM &&
        a.GetFuelLevel() > StrayMinFuel && a.weaponStations.Count > 0 && HasCombatAmmo(a);

    private static bool FliesWith(Aircraft lead, Aircraft a)
    {
        bool rotary = lead.pilots[0].currentState is AIHeloCombatState;
        if (a.NetworkHQ != lead.NetworkHQ || a.pilots[0].currentState is AIHeloCombatState != rotary ||
            !FastMath.InRange(a.transform.position, lead.transform.position, rotary ? HeloGatherM : JetGatherM)) return false;
        float one = lead.GetAircraftParameters().maxSpeed, other = a.GetAircraftParameters().maxSpeed;
        return MathF.Max(one, other) < SpeedMatch * MathF.Min(one, other);
    }

    private bool JoinsFlight(Aircraft a)
    {
        foreach (RuntimePackage p in packages)
        {
            if (!p.Stray || p.Model.Phase == WarAirPhase.Rtb || p.Ships.Count == 0 || p.Ships.Count >= FullFlight ||
                !InCombatState(p.Ships[0].Aircraft) || !FliesWith(p.Ships[0].Aircraft, a)) continue;
            Enlist(p, a);
            return true;
        }
        return false;
    }

    private RuntimePackage NewFlight(Aircraft lead, float now)
    {
        if (!FindWork(lead, out float x, out float z)) return null;
        EnsureFormationCatalog();
        FactionHQ hq = lead.NetworkHQ;
        bool rotary = lead.pilots[0].currentState is AIHeloCombatState;
        GlobalPosition at = lead.GlobalPosition(), home = at;
        Airbase airbase = hq.GetNearestAirbase(lead.transform.position);
        if (airbase != null && airbase.center != null) home = airbase.center.GlobalPosition();
        WarAirPackageKind kind = rotary ? WarAirPackageKind.HeloAttack : WarAirPackageKind.CasStrike;
        WarAirShapeSpec shape = WarAirDoctrine.ResolveShape(kind, WarFormationSize.Flight4);
        var flight = new RuntimePackage
        {
            Stray = true, Shape = shape, OwnerHq = hq, HomeAirbase = airbase, HomeX = home.x, HomeZ = home.z,
            CreatedAtRealtime = now, NextWorkAt = now + WorkSeconds,
            Model = new WarAirPackage(0, lastSideMap != null ? lastSideMap.SideOf(hq) : (byte)0, null, kind, shape.PrimaryFormationId, rotary,
                plannedCount: 1, phase: WarAirPhase.Ingress, x: at.x, z: at.z, targetX: x, targetZ: z, altitudeM: shape.CruiseAltitudeM),
        };
        packages.Add(flight);
        Enlist(flight, lead);
        return flight;
    }

    private void Enlist(RuntimePackage flight, Aircraft a)
    {
        AddShipSlot(flight, a, isEscort: false, isAssaultTransport: false, airborneConfirmed: true);
        WarAirPackage m = flight.Model;
        m.PlannedCount = Math.Max(m.PlannedCount, flight.Ships.Count);

        // Fighters among strikers fly their escort; fighters among themselves are a sweep.
        bool sweep = !m.IsRotary;
        for (int i = 0; i < flight.Ships.Count && sweep; i++) sweep = !HitsGround(flight.Ships[i].Aircraft);
        for (int i = 0; i < flight.Ships.Count; i++)
        {
            ShipSlot s = flight.Ships[i];
            s.IsEscort = !sweep && !HitsGround(s.Aircraft);
            flight.Ships[i] = s;
        }
        WarAirPackageKind kind = m.IsRotary ? WarAirPackageKind.HeloAttack : sweep ? WarAirPackageKind.CapSweep : WarAirPackageKind.CasStrike;
        if (kind == m.Kind) return;
        flight.Shape = WarAirDoctrine.ResolveShape(kind, WarFormationSize.Flight4);
        flight.Flight = null;
        m.Kind = kind;
        m.AltitudeM = flight.Shape.CruiseAltitudeM;
    }

    private static bool HitsGround(Aircraft a)
    {
        if (a.definition.roleIdentity.antiSurface > a.definition.roleIdentity.antiAir) return true;
        foreach (WeaponStation w in a.weaponStations)
            if (w.Ammo > 0 && w.WeaponInfo != null && !w.WeaponInfo.gun && w.WeaponInfo.effectiveness.antiSurface > w.WeaponInfo.effectiveness.antiAir) return true;
        return false;
    }

    /// <summary>Gives a flight its next destination from time to time. False when it has none, or only one aircraft left: it breaks up.</summary>
    private bool HasWork(RuntimePackage flight, float now)
    {
        WarAirPackage m = flight.Model;
        if (m.Phase == WarAirPhase.Rtb || now < flight.NextWorkAt) return true;
        flight.NextWorkAt = now + WorkSeconds;
        if (flight.Ships.Count > 1 && FindWork(flight.Ships[0].Aircraft, out float x, out float z))
        {
            m.TargetX = x;
            m.TargetZ = z;
            if (m.Phase == WarAirPhase.OnStation && Scalar.Distance2D(m.X, m.Z, x, z) > WarAirDoctrine.LetGo * flight.Shape.EngageZoneRadiusM)
                m.Phase = WarAirPhase.Ingress;
            return true;
        }
        foreach (ShipSlot s in flight.Ships)
        {
            AirLobotomyBridge.Release(s.Id);
            packageByUnit.Remove(s.Id);
        }
        return false;
    }

    /// <summary>What the leader would attack by itself; else where the army is attacking; else the mission's nearest objective.</summary>
    private static bool FindWork(Aircraft lead, out float x, out float z)
    {
        x = z = 0f;
        Unit target = CombatAI.ChooseHQTarget(lead, lead.bravery, lead.weaponStations).target;
        if (target == null || !lead.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition at))
        {
            if (WarSpineService.Active != null && WarSpineService.Active.TryGetActiveAirStation(lead.NetworkHQ, out x, out z, out _)) return true;
            if (!MissionPosition.TryGetClosestPosition(lead.NetworkHQ, lead.GlobalPosition(), out at)) return false;
        }
        x = at.x;
        z = at.z;
        return true;
    }
}
