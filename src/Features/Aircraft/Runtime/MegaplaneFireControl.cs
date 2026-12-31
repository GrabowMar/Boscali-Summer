using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Per-Groza fire-control state (auto-aim ROE and belly gun deploy override), synced over MegaplaneNet.
internal sealed class MegaplaneFireControl : MonoBehaviour
{
    private static readonly RaycastHit[] Seen = new RaycastHit[64];
    private Aircraft aircraft;
    private MegaplaneBellyGun belly;
    private float nextDeal, lookTick = -1f;
    private Vector3 lookPoint;
    internal GrozaFireMode FireMode { get; private set; } = GrozaFireMode.AllThreats;
    internal GrozaRailMode RailMode { get; private set; } = GrozaRailMode.Auto;
    internal uint UnitId => aircraft != null ? aircraft.persistentID.Id : 0;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        belly = GetComponent<MegaplaneBellyGun>();
    }

    private void OnEnable() => MegaplaneNet.Register(this);
    private void OnDisable() => MegaplaneNet.Unregister(this);

    private void Update()
    {
        if (aircraft == null || aircraft.disabled || !GameManager.IsLocalAircraft(aircraft)) return;
        MegaplaneTargetCycle.Tick(aircraft);
        if (Time.time < nextDeal) return;
        nextDeal = Time.time + .25f;
        DealTargets();
    }

    // The game deals the selected targets out in turn, blind to where a turret can point. A turret that cannot bear on
    // its share gets the first selected target it can reach.
    private void DealTargets()
    {
        WeaponStation station = aircraft.weaponManager.currentWeaponStation;
        List<Unit> selected = aircraft.weaponManager.GetTargetList();
        if (station == null || station.TurretCount() < 2 || selected.Count < 2) return;
        float range = station.WeaponInfo.targetRequirements.maxRange;
        for (int i = 0; i < station.Turrets.Count; i++)
        {
            Turret turret = station.Turrets[i];
            if (turret == null || !turret.manual || turret.firesWithoutAiming || MegaplaneAutoAim.CanBear(turret, turret.GetTarget(), range)) continue;
            for (int t = 0; t < selected.Count; t++)
            {
                if (!MegaplaneAutoAim.CanBear(turret, selected[t], range)) continue;
                aircraft.SetStationTurretTarget(station.Number, turret.turretIndex, selected[t].persistentID);
                break;
            }
        }
    }

    // Free aim shares one view direction between the whole station, on every machine. Lay each barrel on the point that
    // view meets, allowing for the airframe's own speed: straight down the view, a Bastion shell lands 300 m off at 5 km.
    internal Vector3 LayOnView(Turret turret, WeaponInfo info, Vector3 view)
    {
        if (lookTick != Time.fixedTime)
        {
            lookTick = Time.fixedTime;
            lookPoint = LookPoint(view.normalized, info.targetRequirements.maxRange);
        }
        return GunLay.Aim(lookPoint - turret.elevationTransform.position, Vector3.zero, Vector3.zero, aircraft.rb.linearVelocity, info.muzzleVelocity, info.dragCoef, info.gravMult);
    }

    private Vector3 LookPoint(Vector3 way, float reach)
    {
        Vector3 eye = aircraft.cockpitViewPoint.position;
        if (way.y < -.001f) reach = Mathf.Min(reach, (eye.y - Datum.LocalSeaY) / -way.y);
        int count = Physics.RaycastNonAlloc(eye, way, Seen, Mathf.Max(reach, 1f),
            ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.MusicAreaMask), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (Seen[i].distance < reach && AircraftParts.OwnerOf(Seen[i].collider) != aircraft) reach = Seen[i].distance;
        return eye + way * reach;
    }

    internal void SetFireMode(GrozaFireMode mode, bool fromNet = false)
    {
        if (FireMode == mode) return;
        FireMode = mode;
        if (!fromNet && aircraft != null && aircraft.IsServer && aircraft.persistentID.IsValid)
            MegaplaneNet.Broadcast(UnitId, MegaplaneWire.FireModeIndex, (byte)mode);
    }

    internal void SetRailMode(GrozaRailMode mode, bool fromNet = false)
    {
        if (RailMode == mode) return;
        RailMode = mode;
        if (!fromNet && aircraft != null && aircraft.IsServer && aircraft.persistentID.IsValid)
            MegaplaneNet.Broadcast(UnitId, MegaplaneWire.RailModeIndex, (byte)mode);
    }

    internal void RemoteFireMode(byte value)
    {
        if (aircraft != null && aircraft.IsServer) return;
        if (value <= (byte)GrozaFireMode.HoldFire) SetFireMode((GrozaFireMode)value, fromNet: true);
    }

    internal void RemoteRailMode(byte value)
    {
        if (aircraft != null && aircraft.IsServer) return;
        if (value <= (byte)GrozaRailMode.Stow) SetRailMode((GrozaRailMode)value, fromNet: true);
    }

    // The belly gun on board, or null.
    internal MegaplaneBellyGun BellyGun => belly != null && belly.enabled ? belly : null;

    internal bool AllowsAutoEngagement(Turret turret, Unit target)
    {
        if (target == null || target.disabled) return false;
        if (FireMode == GrozaFireMode.HoldFire) return false;
        // On its own the laser keeps half its bank for missiles.
        if (!(target is Missile) && belly != null && belly.IsLaser && belly.Turret == turret && belly.Charge < .5f) return false;
        if (FireMode == GrozaFireMode.AllThreats) return true;

        // SelectedOnly: point defence still answers incoming/nearby missiles;
        // all other engagements are restricted to targets in the player's selected target list.
        if (target is Missile missile && MegaplaneAutoAim.IsPointDefence(turret))
        {
            if (missile.targetID == aircraft.persistentID) return true;
            if ((missile.transform.position - aircraft.transform.position).sqrMagnitude <= MegaplaneAutoAim.NearbyMissileRangeSqr)
                return true;
        }
        return MegaplaneAutoAim.IsSelectedTarget(aircraft, target);
    }
}

// Coordinated auto-aiming, MWR direct cueing, horizon overlap, and multi-turret target deconfliction
// combining JFD-28 Courier (CourierDefenseCoverage, SuperheavyGroundDefense) and BOTE (TurretPatches).
internal static class MegaplaneAutoAim
{
    internal const float NearbyMissileRange = 2000f;
    internal const float NearbyMissileRangeSqr = NearbyMissileRange * NearbyMissileRange;

    [ThreadStatic] internal static Turret AutoFiringTurret;

    internal static bool IsPointDefence(Turret turret)
    {
        WeaponInfo info = turret != null ? turret.GetWeaponStation()?.WeaponInfo : null;
        return info != null && (info == MegaplaneGuns.Coil || info == MegaplaneGuns.Zarnitsa || Hc90Weapons.IsPointDefence(turret));
    }

    internal static bool IsSelectedTarget(Aircraft aircraft, Unit target)
    {
        if (aircraft == null || target == null || aircraft.weaponManager == null) return false;
        List<Unit> selected = aircraft.weaponManager.GetTargetList();
        if (selected == null || selected.Count == 0) return false;
        for (int i = 0; i < selected.Count; i++)
            if (selected[i] == target) return true;
        return false;
    }

    internal static bool CanBear(Turret turret, Unit target, float range)
    {
        if (target == null || target.disabled) return false;
        Vector3 way = target.transform.position - (turret.elevationTransform != null ? turret.elevationTransform : turret.transform).position;
        return way.sqrMagnitude < range * range &&
               (turret.firingCones == null || turret.firingCones.Length == 0 || FiringConeChecker.VectorWithinFiringCones(turret.firingCones, way, out _));
    }

    // Missile warnings (Coils, laser) and the pilot's selected targets (every automatic turret) join the search before
    // it picks. A stowed belly gun searches too, to know when to come down.
    internal static void InjectPriorityTargets(Turret turret, List<Unit> potentialTargets)
    {
        if (turret.manual || potentialTargets == null || turret.GetAttachedUnit() is not Aircraft aircraft || aircraft.disabled) return;
        WeaponStation station = turret.GetWeaponStation();
        if (station == null || station.Ammo <= 0 || station.WeaponInfo == null) return;
        float range = station.WeaponInfo.targetRequirements.maxRange;

        MissileWarning warning = IsPointDefence(turret) ? aircraft.GetMissileWarningSystem() : null;
        if (warning != null && warning.knownMissiles != null)
            for (int i = 0; i < warning.knownMissiles.Count; i++)
                if (CanBear(turret, warning.knownMissiles[i], range) && !potentialTargets.Contains(warning.knownMissiles[i]))
                    potentialTargets.Add(warning.knownMissiles[i]);

        List<Unit> selected = aircraft.weaponManager.GetTargetList();
        for (int i = 0; i < selected.Count; i++)
            if (CanBear(turret, selected[i], range) && selected[i].NetworkHQ != aircraft.NetworkHQ && !potentialTargets.Contains(selected[i]))
                potentialTargets.Add(selected[i]);
    }

    // Coordinated multi-turret target spreading and priority ranking (adapted from SuperheavyGroundDefense).
    // Returns false to reject candidate outright; sets overrideScore to true when candidate outranks current target.
    internal static bool EvaluatePriority(Turret turret, Unit candidate, Unit currentTarget, out bool outranksCurrent)
    {
        outranksCurrent = false;
        if (turret == null || turret.manual) return true;
        Unit attached = turret.GetAttachedUnit();
        if (attached is not Aircraft aircraft || !MegaplaneGuns.Carries(aircraft)) return true;
        WeaponStation station = turret.GetWeaponStation();
        if (station == null || station.WeaponInfo == null || station.Ammo <= 0) return false;

        MegaplaneFireControl fc = aircraft.GetComponent<MegaplaneFireControl>();
        int candidateRank = RankTarget(turret, aircraft, station, fc, candidate);
        if (candidateRank <= 0) return false;

        int currentRank = RankTarget(turret, aircraft, station, fc, currentTarget);
        if (candidateRank < currentRank) return false;
        if (candidateRank > currentRank) outranksCurrent = true;
        return true;
    }

    private static int RankTarget(Turret turret, Aircraft aircraft, WeaponStation station, MegaplaneFireControl fc, Unit target)
    {
        if (target == null || target.disabled || target.NetworkHQ == null || target.NetworkHQ == aircraft.NetworkHQ)
            return 0;

        float maxRange = station.WeaponInfo.targetRequirements.maxRange;
        if ((target.transform.position - turret.transform.position).sqrMagnitude > maxRange * maxRange)
            return 0;

        if (Hc90Weapons.OwnShipInTheWay(turret, target)) return 0;

        bool pointDefence = IsPointDefence(turret);
        bool selected = IsSelectedTarget(aircraft, target);
        int tier;

        if (target is Missile missile)
        {
            if (missile.targetID == aircraft.persistentID)
                tier = pointDefence ? 40 : 12;
            else if ((missile.transform.position - aircraft.transform.position).sqrMagnitude <= NearbyMissileRangeSqr)
                tier = pointDefence ? 30 : 10;
            else
                tier = selected ? 20 : (pointDefence ? 8 : 0);
        }
        else if (selected)
        {
            tier = 22;
        }
        else
        {
            // In SelectedOnly ROE, non-selected non-missile targets are not auto-engaged.
            if (fc != null && fc.FireMode == GrozaFireMode.SelectedOnly) return 0;
            tier = 10;
        }

        if (tier <= 0) return 0;

        // Multi-turret deconfliction: if another active sibling turret with a clear path already engages this
        // target, give uncovered targets of the same tier a +4 preference so batteries spread fire naturally.
        bool covered = IsCoveredBySibling(turret, aircraft, station, target);
        return covered ? tier : tier + 4;
    }

    private static bool IsCoveredBySibling(Turret self, Aircraft aircraft, WeaponStation ownStation, Unit target)
    {
        if (ownStation == null || ownStation.Turrets == null || ownStation.Turrets.Count < 2) return false;
        for (int i = 0; i < ownStation.Turrets.Count; i++)
        {
            Turret other = ownStation.Turrets[i];
            if (other == null || other == self || other.manual || other.stowed || !other.gameObject.activeInHierarchy) continue;
            if (other.GetTarget() != target) continue;
            MegaplaneBatteryMount mount = other.GetComponentInParent<MegaplaneBatteryMount>();
            if (mount != null && !mount.Available) continue;
            Weapon[] barrels = MegaplaneBatteryMount.BarrelsOf(other);
            Weapon aim = MegaplaneBatteryMount.AimWeapon(other, barrels);
            if (aim == null || aim.GetAmmoTotal() <= 0) continue;

            Vector3 toTarget = target.transform.position - aim.transform.position;
            float dist = toTarget.magnitude;
            if (dist < 1f || dist > ownStation.WeaponInfo.targetRequirements.maxRange) continue;
            if (other.firingCones != null && other.firingCones.Length > 0 &&
                !FiringConeChecker.VectorWithinFiringCones(other.firingCones, toTarget, out _))
                continue;

            float clearance = Mathf.Min(200f, dist - target.maxRadius - 50f);
            if (clearance <= 0f || !Physics.Raycast(aim.transform.position, toTarget / dist, clearance, ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.MusicAreaMask)))
                return true;
        }
        return false;
    }
}

// Cycles selected HUD targets after firing (available from the radial menu for Groza and all aircraft).
internal static class MegaplaneTargetCycle
{
    private const float LaunchDebounce = .06f;
    private const float VolleyGatherWindow = .12f;
    private const float RapidGunCooldown = 1.5f;

    private static bool fallbackEnabled;
    private static float lastCycleTime = float.NegativeInfinity;
    private static float pendingCycleAt = float.NegativeInfinity;
    private static float nextGunCycleAllowed = float.NegativeInfinity;
    private static Aircraft pendingAircraft;

    internal static bool Enabled
    {
        get => MegaplaneSettings.Current != null ? MegaplaneSettings.Current.CycleTargetsOnFire.Value : fallbackEnabled;
        set
        {
            fallbackEnabled = value;
            if (MegaplaneSettings.Current != null)
                MegaplaneSettings.Current.CycleTargetsOnFire.Value = value;
            if (!value) ClearPending();
        }
    }

    internal static void Toggle()
    {
        Enabled = !Enabled;
        HudBus.Notice("sys", Enabled ? HudTone.Ready : HudTone.Info,
            Enabled ? "CYCLE TARGETS ON FIRE: ON" : "CYCLE TARGETS ON FIRE: OFF");
    }

    internal static void ClearPending()
    {
        pendingCycleAt = float.NegativeInfinity;
        pendingAircraft = null;
    }

    internal static void OnStoreLaunched(Aircraft aircraft, WeaponStation station)
    {
        // A salvo already sends one round to each target, by list index.
        if (!Enabled || aircraft == null || station == null || station.Cargo || station.SalvoInProgress) return;
        if (!GameManager.IsLocalAircraft(aircraft)) return;
        if (Time.unscaledTime - lastCycleTime < LaunchDebounce) return;
        TryRotatePrimaryTarget(out _);
    }

    internal static void OnGunShot(Aircraft aircraft, WeaponStation station, int roundsFired)
    {
        if (!Enabled || roundsFired <= 0 || aircraft == null || station == null || station.Cargo) return;
        if (!GameManager.IsLocalAircraft(aircraft)) return;
        if (aircraft.weaponManager == null || aircraft.weaponManager.currentWeaponStation != station) return;

        float now = Time.unscaledTime;
        if (now < nextGunCycleAllowed) return;

        float interval = station.WeaponInfo != null ? station.WeaponInfo.fireInterval : 0f;
        if (interval >= .4f)
        {
            // Heavy guns (RG-460 Perun, BL-155 Bastion): wait a tiny volley-gather window so all
            // simultaneous barrels hit the current target together, then rotate once to the next target.
            pendingAircraft = aircraft;
            if (pendingCycleAt < now)
                pendingCycleAt = now + VolleyGatherWindow;
            nextGunCycleAllowed = now + Mathf.Max(.45f, interval * .5f);
        }
        else
        {
            // Rapid-fire cannons / CR-30 Coil batteries: step targets smoothly during sustained bursts.
            if (TryRotatePrimaryTarget(out _))
                nextGunCycleAllowed = now + RapidGunCooldown;
        }
    }

    internal static void Tick(Aircraft local)
    {
        if (pendingAircraft == null || Time.unscaledTime < pendingCycleAt) return;
        Aircraft targetAircraft = pendingAircraft;
        ClearPending();
        if (!Enabled || targetAircraft != local) return;
        TryRotatePrimaryTarget(out _);
    }

    internal static bool TryRotatePrimaryTarget(out Unit newPrimary)
    {
        newPrimary = null;
        CombatHUD hud = CombatHUD.i;
        if (hud == null || hud.aircraft == null) return false;
        List<Unit> targets = hud.GetTargetList();
        if (targets == null || targets.Count < 2) return false;

        Unit first = targets[0];
        if (first == null) return false;

        lastCycleTime = Time.unscaledTime;
        if (first.disabled) hud.DeSelectUnit(first);
        else
        {
            // The HUD and the weapon manager share this list and insert new targets at the front: move the entry, keep its marker.
            targets.RemoveAt(0);
            targets.Add(first);
            hud.aircraft.weaponManager.TargetListChanged();
        }
        newPrimary = targets.Count > 0 ? targets[0] : null;
        return newPrimary != null;
    }
}

// Radial menu bridge for KY-44 Groza fire control, belly gun override, and cargo ramp operations.
internal static class MegaplaneControls
{
    internal static bool TryRead(out GrozaControlStatus status)
    {
        status = default;
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || !MegaplaneTemplate.Is(carrier) || carrier.disabled)
            return false;

        MegaplaneFireControl fc = carrier.GetComponent<MegaplaneFireControl>();
        MegaplaneRamp ramp = carrier.GetComponent<MegaplaneRamp>();

        status.FireMode = fc != null ? fc.FireMode : GrozaFireMode.AllThreats;
        MegaplaneBellyGun gun = fc != null ? fc.BellyGun : null;
        status.BellyGun = gun != null ? gun.Label : null;
        status.RailMode = fc != null ? fc.RailMode : GrozaRailMode.Auto;
        status.RailState = gun != null ? gun.Status : null;
        status.HasCargo = ramp != null && ramp.HasCargo;
        status.CargoRemaining = ramp != null ? ramp.RemainingCargo : 0;
        status.CargoQueued = ramp != null ? ramp.QueuedDrops : 0;
        status.RampHeld = ramp != null && ramp.HoldOpen;
        return true;
    }

    internal static void CycleFireMode()
    {
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || !MegaplaneTemplate.Is(carrier) || carrier.disabled) return;
        MegaplaneFireControl fc = carrier.GetComponent<MegaplaneFireControl>();
        if (fc == null) return;
        GrozaFireMode next = (GrozaFireMode)(((int)fc.FireMode + 1) % 3);
        if (carrier.IsServer)
        {
            fc.SetFireMode(next);
        }
        else
        {
            byte verb = next switch
            {
                GrozaFireMode.SelectedOnly => MegaplaneWire.FireModeSelectedVerb,
                GrozaFireMode.HoldFire => MegaplaneWire.FireModeHoldVerb,
                _ => MegaplaneWire.FireModeAllVerb,
            };
            if (!MegaplaneNet.Ask(carrier, verb))
            {
                HudBus.Notice("sys", HudTone.Caution, "FIRE CONTROL UNAVAILABLE");
                return;
            }
            fc.SetFireMode(next, fromNet: true);
        }
        HudBus.Notice("sys", next == GrozaFireMode.HoldFire ? HudTone.Caution : HudTone.Info,
            "AUTO-AIM ROE: " + FireModeLabel(next));
    }

    internal static void CycleRailMode()
    {
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || !MegaplaneTemplate.Is(carrier) || carrier.disabled) return;
        MegaplaneFireControl fc = carrier.GetComponent<MegaplaneFireControl>();
        MegaplaneBellyGun gun = fc != null ? fc.BellyGun : null;
        if (gun == null) return;
        GrozaRailMode next = (GrozaRailMode)(((int)fc.RailMode + 1) % 3);
        if (next == GrozaRailMode.Deploy && carrier.NetworkgearDeployed)
        {
            HudBus.Notice("sys", HudTone.Caution, "RAISE LANDING GEAR TO DEPLOY " + gun.Label);
            return;
        }
        if (carrier.IsServer)
        {
            fc.SetRailMode(next);
        }
        else
        {
            byte verb = next switch
            {
                GrozaRailMode.Deploy => MegaplaneWire.RailDeployVerb,
                GrozaRailMode.Stow => MegaplaneWire.RailStowVerb,
                _ => MegaplaneWire.RailAutoVerb,
            };
            if (!MegaplaneNet.Ask(carrier, verb))
            {
                HudBus.Notice("sys", HudTone.Caution, gun.Label + " CONTROL UNAVAILABLE");
                return;
            }
            fc.SetRailMode(next, fromNet: true);
        }
        HudBus.Notice("sys", HudTone.Info, gun.Label + " MODE: " + RailModeLabel(next));
    }

    internal static void ToggleRampHold()
    {
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || !MegaplaneTemplate.Is(carrier) || carrier.disabled) return;
        MegaplaneRamp ramp = carrier.GetComponent<MegaplaneRamp>();
        if (ramp == null) return;
        ramp.ToggleHoldOpen();
        HudBus.Notice("sys", HudTone.Info, ramp.HoldOpen ? "CARGO RAMP HELD OPEN" : "CARGO RAMP AUTO");
    }

    internal static void ToggleCargoDropAll()
    {
        if (!GameManager.GetLocalAircraft(out Aircraft carrier) || !MegaplaneTemplate.Is(carrier) || carrier.disabled) return;
        MegaplaneRamp ramp = carrier.GetComponent<MegaplaneRamp>();
        if (ramp == null) return;
        bool wasQueued = ramp.QueuedDrops > 0;
        ramp.ToggleDropAll();
        if (wasQueued) HudBus.Notice("sys", HudTone.Info, "CARGO DROP QUEUE CANCELLED");
        else if (ramp.QueuedDrops > 0) HudBus.Notice("sys", HudTone.Ready, "DROPPING ALL CARGO", ramp.QueuedDrops + " LOADS QUEUED");
        else HudBus.Notice("sys", HudTone.Caution, "NO CARGO REMAINING");
    }

    internal static string FireModeLabel(GrozaFireMode mode) => mode switch
    {
        GrozaFireMode.SelectedOnly => "SELECTED ONLY",
        GrozaFireMode.HoldFire => "HOLD FIRE",
        _ => "ALL THREATS",
    };

    internal static string RailModeLabel(GrozaRailMode mode) => mode switch
    {
        GrozaRailMode.Deploy => "DEPLOYED",
        GrozaRailMode.Stow => "STOWED",
        _ => "AUTO",
    };
}
