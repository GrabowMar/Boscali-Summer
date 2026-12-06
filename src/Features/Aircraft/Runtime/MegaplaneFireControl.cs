using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Per-Groza fire-control state (auto-aim ROE and ventral railgun deploy override), synced over MegaplaneNet.
internal sealed class MegaplaneFireControl : MonoBehaviour
{
    private Aircraft aircraft;
    private MegaplaneRailgun railgun;
    internal GrozaFireMode FireMode { get; private set; } = GrozaFireMode.AllThreats;
    internal GrozaRailMode RailMode { get; private set; } = GrozaRailMode.Auto;
    internal uint UnitId => aircraft != null ? aircraft.persistentID.Id : 0;

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        railgun = GetComponent<MegaplaneRailgun>();
    }

    private void OnEnable() => MegaplaneNet.Register(this);
    private void OnDisable() => MegaplaneNet.Unregister(this);

    private void Update()
    {
        if (aircraft != null && GameManager.IsLocalAircraft(aircraft))
            MegaplaneTargetCycle.Tick(aircraft);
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

    internal bool HasTrident => railgun != null && railgun.enabled;

    internal string RailStatusText()
    {
        if (railgun == null || !railgun.enabled) return "UNFITTED";
        if (aircraft != null && aircraft.NetworkgearDeployed) return "GEAR LOCK";
        WeaponStation st = railgun.Turret != null ? railgun.Turret.GetWeaponStation() : null;
        return railgun.Phase switch
        {
            Domain.RailgunPhase.Opening => "OPENING",
            Domain.RailgunPhase.Lowering => "LOWERING",
            Domain.RailgunPhase.Homing => "CENTERING",
            Domain.RailgunPhase.Raising => "RAISING",
            Domain.RailgunPhase.Closing => "CLOSING",
            Domain.RailgunPhase.Deployed => st == null || st.Ammo <= 0 ? "EMPTY" : railgun.Charge < 1f ? "CHARGING" : "READY",
            _ => "STOWED",
        };
    }

    internal bool AllowsAutoEngagement(Turret turret, Unit target)
    {
        if (target == null || target.disabled) return false;
        if (FireMode == GrozaFireMode.HoldFire) return false;
        if (FireMode == GrozaFireMode.AllThreats) return true;

        // SelectedOnly: Coil batteries still defend against incoming/nearby missiles;
        // all other engagements are restricted to targets in the player's selected target list.
        if (target is Missile missile && MegaplaneAutoAim.IsCoilTurret(turret))
        {
            if (missile.targetID == aircraft.persistentID) return true;
            if ((missile.transform.position - aircraft.transform.position).sqrMagnitude <= MegaplaneAutoAim.NearbyMissileRangeSqr)
                return true;
        }
        return MegaplaneAutoAim.IsSelectedTarget(aircraft, target);
    }

    internal static void SyncStationTurrets(Aircraft owner)
    {
        if (owner == null || owner.weaponManager == null || owner.weaponStations == null) return;
        bool isLocalPlayer = owner.Player != null && owner.Player.IsLocalPlayer;
        bool autoControl = CombatHUD.i != null && CombatHUD.i.turretAutoControl;
        WeaponStation active = owner.weaponManager.currentWeaponStation;

        for (int i = 0; i < owner.weaponStations.Count; i++)
        {
            WeaponStation station = owner.weaponStations[i];
            if (station == null || station.Turrets == null || station.Turrets.Count == 0) continue;
            bool manual = isLocalPlayer && station == active && !autoControl;
            for (int t = 0; t < station.Turrets.Count; t++)
            {
                Turret turret = station.Turrets[t];
                if (turret != null && turret.manual != manual)
                    turret.SetManual(manual);
            }
        }
    }
}

// Coordinated auto-aiming, MWR direct cueing, horizon overlap, and multi-turret target deconfliction
// combining JFD-28 Courier (CourierDefenseCoverage, SuperheavyGroundDefense) and BOTE (TurretPatches).
internal static class MegaplaneAutoAim
{
    internal const float NearbyMissileRange = 2000f;
    internal const float NearbyMissileRangeSqr = NearbyMissileRange * NearbyMissileRange;
    private const float CoilMinElevation = -6f;
    private const float CoilConeAngle = 96f;

    private static readonly MethodInfo ChooseTargetMethod = AccessTools.Method(typeof(Turret), "ChooseTarget", new[] { typeof(bool) });

    [ThreadStatic] internal static Turret AutoFiringTurret;

    internal static bool IsCoilTurret(Turret turret)
    {
        if (turret == null || MegaplaneGuns.Coil == null) return false;
        WeaponStation st = turret.GetWeaponStation();
        return st != null && st.WeaponInfo == MegaplaneGuns.Coil;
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

    // CourierDefenseCoverage: widen Coil horizon overlap so head-on co-altitude missiles are never missed.
    internal static void EnsureCoilCoverage(Turret turret)
    {
        if (!IsCoilTurret(turret)) return;
        if (turret.minElevation > CoilMinElevation) turret.minElevation = CoilMinElevation;
        if (turret.firingCones == null) return;
        for (int i = 0; i < turret.firingCones.Length; i++)
        {
            FiringCone cone = turret.firingCones[i];
            if (cone != null && !cone.exclusion && cone.coneAngle < CoilConeAngle)
                cone.coneAngle = CoilConeAngle;
        }
    }

    // Inject MWR missiles (for Coils) and player-selected targets (for all Groza auto-turrets) directly into potentialTargets.
    internal static void InjectPriorityTargets(Turret turret, List<Unit> potentialTargets)
    {
        if (turret == null || turret.manual || turret.stowed || potentialTargets == null) return;
        Unit attached = turret.GetAttachedUnit();
        if (attached is not Aircraft aircraft || !MegaplaneTemplate.Is(aircraft) || aircraft.disabled) return;
        WeaponStation station = turret.GetWeaponStation();
        if (station == null || station.Ammo <= 0 || station.WeaponInfo == null) return;

        Transform origin = turret.elevationTransform != null ? turret.elevationTransform : turret.transform;
        float maxRange = station.WeaponInfo.targetRequirements.maxRange;
        float maxRangeSqr = maxRange * maxRange;
        FiringCone[] cones = turret.firingCones;
        bool added = false;

        // 1. Direct Missile Warning Receiver cueing for CR-30 Coil batteries (zero datalink delay).
        if (IsCoilTurret(turret))
        {
            MissileWarning warning = aircraft.GetMissileWarningSystem();
            if (warning != null && warning.knownMissiles != null)
            {
                for (int i = 0; i < warning.knownMissiles.Count; i++)
                {
                    Missile missile = warning.knownMissiles[i];
                    if (missile == null || missile.disabled || potentialTargets.Contains(missile)) continue;
                    Vector3 offset = missile.transform.position - origin.position;
                    if (offset.sqrMagnitude > maxRangeSqr) continue;
                    if (cones != null && cones.Length > 0 && !FiringConeChecker.VectorWithinFiringCones(cones, offset, out _)) continue;
                    potentialTargets.Add(missile);
                    added = true;
                }
            }
        }

        // 2. Direct player-selected target cueing for all auto-turrets (Coils, Bastions, Trident, VLS).
        if (aircraft.weaponManager != null)
        {
            List<Unit> selected = aircraft.weaponManager.GetTargetList();
            if (selected != null)
            {
                for (int i = 0; i < selected.Count; i++)
                {
                    Unit target = selected[i];
                    if (target == null || target.disabled || target.NetworkHQ == aircraft.NetworkHQ || potentialTargets.Contains(target)) continue;
                    Vector3 offset = target.transform.position - origin.position;
                    if (offset.sqrMagnitude > maxRangeSqr) continue;
                    if (cones != null && cones.Length > 0 && !FiringConeChecker.VectorWithinFiringCones(cones, offset, out _)) continue;
                    potentialTargets.Add(target);
                    added = true;
                }
            }
        }

        if (added && ChooseTargetMethod != null)
            ChooseTargetMethod.Invoke(turret, new object[] { true });
    }

    // Coordinated multi-turret target spreading and priority ranking (adapted from SuperheavyGroundDefense).
    // Returns false to reject candidate outright; sets overrideScore to true when candidate outranks current target.
    internal static bool EvaluatePriority(Turret turret, Unit candidate, Unit currentTarget, out bool outranksCurrent)
    {
        outranksCurrent = false;
        if (turret == null || turret.manual) return true;
        Unit attached = turret.GetAttachedUnit();
        if (attached is not Aircraft aircraft || !MegaplaneTemplate.Is(aircraft)) return true;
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

        bool isCoil = IsCoilTurret(turret);
        bool selected = IsSelectedTarget(aircraft, target);
        int tier;

        if (target is Missile missile)
        {
            if (missile.targetID == aircraft.persistentID)
                tier = isCoil ? 40 : 12;
            else if ((missile.transform.position - aircraft.transform.position).sqrMagnitude <= NearbyMissileRangeSqr)
                tier = isCoil ? 30 : 10;
            else
                tier = selected ? 20 : (isCoil ? 8 : 0);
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
            if (clearance <= 0f || !Physics.Raycast(aim.transform.position, toTarget / dist, clearance, ~(int)PhysicsLayers.ExclusionZonesMask))
                return true;
        }
        return false;
    }
}

// Cycles selected HUD targets after firing (available from the radial menu for Groza and all aircraft).
// Uses CombatHUD.DeSelectUnit + SelectUnit to rotate targets[0] to the tail while keeping HUD markers,
// TargetCam, WeaponManager.targetList, and auto-turrets cleanly synchronized.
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

    internal static void CycleNowManual()
    {
        if (TryRotatePrimaryTarget(out Unit next))
        {
            string label = next != null && next.definition != null ? next.definition.unitName : "NEXT";
            HudBus.Notice("sys", HudTone.Info, "TARGET CYCLED", label.ToUpperInvariant());
        }
    }

    internal static void ClearPending()
    {
        pendingCycleAt = float.NegativeInfinity;
        pendingAircraft = null;
    }

    internal static void OnStoreLaunched(Aircraft aircraft, WeaponStation station)
    {
        if (!Enabled || aircraft == null || station == null || station.Cargo) return;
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
            // Heavy guns (RG-240 Trident, BL-155 Bastion): wait a tiny volley-gather window so all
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
        if (hud == null) return false;
        List<Unit> targets = hud.GetTargetList();
        if (targets == null || targets.Count < 2) return false;

        Unit first = targets[0];
        if (first == null) return false;

        lastCycleTime = Time.unscaledTime;
        hud.DeSelectUnit(first);
        if (!first.disabled) hud.SelectUnit(first);

        List<Unit> updated = hud.GetTargetList();
        newPrimary = updated != null && updated.Count > 0 ? updated[0] : null;

        // Immediately cue Groza's active auto-aiming turrets onto the newly promoted primary target.
        if (newPrimary != null && hud.aircraft != null && MegaplaneTemplate.Is(hud.aircraft) &&
            hud.aircraft.weaponManager != null && hud.aircraft.weaponManager.currentWeaponStation != null)
        {
            WeaponStation active = hud.aircraft.weaponManager.currentWeaponStation;
            if (active.Turrets != null && hud.turretAutoControl)
            {
                for (int i = 0; i < active.Turrets.Count; i++)
                {
                    Turret t = active.Turrets[i];
                    if (t != null && !t.manual && !t.stowed)
                        t.SetTarget(newPrimary.persistentID, active.Number);
                }
            }
        }
        return newPrimary != null;
    }
}

// Radial menu bridge for KY-44 Groza fire control, Trident railgun override, and cargo ramp operations.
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
        status.HasTrident = fc != null && fc.HasTrident;
        status.RailMode = fc != null ? fc.RailMode : GrozaRailMode.Auto;
        status.RailState = fc != null ? fc.RailStatusText() : "STOWED";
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
        if (fc == null || !fc.HasTrident) return;
        GrozaRailMode next = (GrozaRailMode)(((int)fc.RailMode + 1) % 3);
        if (next == GrozaRailMode.Deploy && carrier.NetworkgearDeployed)
        {
            HudBus.Notice("sys", HudTone.Caution, "RAISE LANDING GEAR TO DEPLOY TRIDENT");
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
                HudBus.Notice("sys", HudTone.Caution, "TRIDENT CONTROL UNAVAILABLE");
                return;
            }
            fc.SetRailMode(next, fromNet: true);
        }
        HudBus.Notice("sys", HudTone.Info, "TRIDENT MODE: " + RailModeLabel(next));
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
