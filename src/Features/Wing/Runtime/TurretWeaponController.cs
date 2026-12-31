using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Unified weapons, turret aiming, ballistic solver, FireControl gating, radar EMCON, SAM radar-link,
/// own-hull line-of-fire safety, SPAAG proximity-fuse assist, and tactical-map indirect fire controller
/// for possessed ground vehicles, ships, and static emplacements.
/// </summary>
internal sealed class TurretWeaponController
{
    private sealed class UnitCombatState
    {
        public Unit Unit;
        public Radar OnboardRadar;
        public bool OrigRadarActive;
        public readonly List<WeaponGroup> Groups = new List<WeaponGroup>(8);
        public readonly Dictionary<int, Turret> TurretByStation = new Dictionary<int, Turret>(16);
        public readonly Dictionary<Turret, bool> OrigTurretManual = new Dictionary<Turret, bool>(8);
        public readonly List<Turret> AllTurrets = new List<Turret>(8);
        public readonly List<int> ContinuousFiringStations = new List<int>(4);
        public readonly Dictionary<int, bool> BlockedStations = new Dictionary<int, bool>(16);
        public readonly Dictionary<int, bool> OutOfArcStations = new Dictionary<int, bool>(16);
        public Turret ActiveDisplayTurret;
        public Transform PreferredOpticMount;
        public int SelectedGroupIndex = -1;
        public TurretAiStance UnselectedStance = TurretAiStance.Defense;
        public RippleFireState RippleState;
        public bool FireControlMapActive;
        public bool FireControlHighArc;
        public bool HasFireControlTarget;
        public GlobalPosition FireControlTargetPos;
        public uint FireControlTargetUnitId;
        public string FireControlTargetLabel = string.Empty;
        public bool LastShotBlocked;
        public float LastBlockedDistance;
        public BallisticSolution LastSolution;
        public bool HasLastSolution;
        public Vector3 LastAimWorldPoint;
        public bool HasLastAimWorldPoint;
        public Unit LastLockedTarget;
        public float LastThreatScanTime;
        public int CachedThreatCount;
        public float CachedClosestThreatBearing;
        public float CachedClosestThreatRange;
        public bool CachedHasThreatBearing;
        public float LastCountermeasureTime;
    }

    private const int MaxProxCandidates = 64;

    private readonly Dictionary<uint, UnitCombatState> states = new Dictionary<uint, UnitCombatState>(16);
    private readonly List<int> scratchFireStations = new List<int>(16);
    private readonly List<uint> scratchDead = new List<uint>(8);
    private readonly ProxFuseCandidate[] proxBuffer = new ProxFuseCandidate[MaxProxCandidates];
    private readonly RaycastHit[] hullHits = new RaycastHit[16];
    private bool internalStationFire;

    public bool IsInternalStationFire => internalStationFire;

    public bool IsAttached(Unit unit) =>
        unit != null && unit.persistentID.IsValid && states.ContainsKey(unit.persistentID.Id);

    public Transform Attach(Unit unit, TurretAiStance initialStance)
    {
        if (unit == null || !unit.persistentID.IsValid)
            return null;

        uint unitId = unit.persistentID.Id;
        if (states.TryGetValue(unitId, out UnitCombatState existing))
            return existing.PreferredOpticMount;

        var st = new UnitCombatState
        {
            Unit = unit,
            OnboardRadar = unit.GetComponentInChildren<Radar>(true),
            UnselectedStance = initialStance,
        };

        st.OrigRadarActive = st.OnboardRadar == null || st.OnboardRadar.activated;

        Turret[] turrets = unit.GetComponentsInChildren<Turret>(true);
        if (turrets != null)
        {
            for (int i = 0; i < turrets.Length; i++)
            {
                Turret t = turrets[i];
                if (t == null) continue;
                st.AllTurrets.Add(t);
                st.OrigTurretManual[t] = GameRefs.UnitControlRefs.TurretManualRef != null &&
                    GameRefs.UnitControlRefs.TurretManualRef(t);

                WeaponStation[] tStations = GameRefs.GroundRefs.TurretWeaponStationsRef != null
                    ? GameRefs.GroundRefs.TurretWeaponStationsRef(t)
                    : null;
                if (tStations != null)
                {
                    for (int k = 0; k < tStations.Length; k++)
                    {
                        if (tStations[k] != null)
                            st.TurretByStation[tStations[k].Number] = t;
                    }
                }
            }
        }

        // Build weapon station descriptors for WeaponGroupPlanner
        var descriptors = new List<WeaponStationDescriptor>(unit.weaponStations != null ? unit.weaponStations.Count : 0);
        if (unit.weaponStations != null)
        {
            for (int i = 0; i < unit.weaponStations.Count; i++)
            {
                WeaponStation ws = unit.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || ws.WeaponInfo.hideInDisplay)
                    continue;

                st.TurretByStation.TryGetValue(ws.Number, out Turret parentTurret);
                WeaponInfo info = ws.WeaponInfo;
                bool isTurret = parentTurret != null;
                bool onlyDef = isTurret && GameRefs.UnitControlRefs.TurretOnlyDefensiveRef != null &&
                    GameRefs.UnitControlRefs.TurretOnlyDefensiveRef(parentTurret);
                bool firesNoAim = isTurret && GameRefs.UnitControlRefs.TurretFiresWithoutAimingRef != null &&
                    GameRefs.UnitControlRefs.TurretFiresWithoutAimingRef(parentTurret);

                WeaponGroupCategory cat = ClassifyWeapon(info, onlyDef, firesNoAim);
                bool isPd = onlyDef || cat == WeaponGroupCategory.PointDefense ||
                    (info.energy && (info.targetRequirements.maxRange <= 10000f ||
                        (info.effectiveness.antiMissile > 0f && info.effectiveness.antiSurface <= 0.05f))) ||
                    (info.gun && info.fireInterval <= 0.1f && info.effectiveness.antiMissile >= 0.35f &&
                        info.targetRequirements.maxRange <= 5000f);
                bool reqRadar = RequiresRadarGuidance(info, ws);
                bool supportsIndirect = SupportsIndirectFire(info, cat, unit is Ship);

                string key = !string.IsNullOrEmpty(info.weaponName) ? info.weaponName : info.name;
                string label = !string.IsNullOrEmpty(info.shortName) ? info.shortName : key;

                descriptors.Add(new WeaponStationDescriptor(
                    ws.Number,
                    key,
                    label,
                    cat,
                    isTurret,
                    isPd,
                    firesNoAim,
                    reqRadar,
                    info.fireInterval,
                    info.targetRequirements.maxRange,
                    supportsIndirect));
            }
        }

        List<WeaponGroup> built = WeaponGroupPlanner.BuildGroups(descriptors);
        for (int i = 0; i < built.Count; i++)
            st.Groups.Add(built[i]);

        st.SelectedGroupIndex = WeaponGroupPlanner.PickDefaultGroupIndex(st.Groups);
        st.PreferredOpticMount = FindPreferredOpticMount(unit, st);
        states[unitId] = st;
        return st.PreferredOpticMount;
    }

    public void Detach(uint unitId)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st))
            return;

        states.Remove(unitId);

        Unit u = st.Unit;
        if (u == null) return;

        // Stop any continuous-fire stations immediately
        StopAllContinuousFiring(st);

        // A radar left on standby would keep the unit blind for good.
        if (st.OnboardRadar != null) st.OnboardRadar.activated = st.OrigRadarActive;

        // Restore original turret manual flags & weapon safeties cleanly
        for (int i = 0; i < st.AllTurrets.Count; i++)
        {
            Turret t = st.AllTurrets[i];
            if (t == null) continue;
            bool origManual = st.OrigTurretManual.TryGetValue(t, out bool m) && m;
            if (GameRefs.UnitControlRefs.TurretManualRef != null)
                GameRefs.UnitControlRefs.TurretManualRef(t) = origManual;
            t.enabled = true;
        }
    }

    public int GetGroupCount(uint unitId) =>
        states.TryGetValue(unitId, out UnitCombatState st) ? st.Groups.Count : 0;

    public int GetSelectedGroupIndex(uint unitId) =>
        states.TryGetValue(unitId, out UnitCombatState st) ? st.SelectedGroupIndex : -1;

    public bool SelectGroup(uint unitId, int groupIndex)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st))
            return false;

        int clamped = groupIndex < 0 ? -1 : (st.Groups.Count == 0 ? -1 : Math.Clamp(groupIndex, 0, st.Groups.Count - 1));
        if (clamped == st.SelectedGroupIndex)
            return false;

        StopAllContinuousFiring(st);
        st.SelectedGroupIndex = clamped;
        st.ActiveDisplayTurret = null;
        st.BlockedStations.Clear();
        st.OutOfArcStations.Clear();
        st.RippleState.Reset();
        if (clamped < 0 || clamped >= st.Groups.Count || !st.Groups[clamped].SupportsIndirectFire)
        {
            st.HasFireControlTarget = false;
            st.FireControlTargetUnitId = 0u;
            st.FireControlTargetLabel = string.Empty;
        }
        st.PreferredOpticMount = FindPreferredOpticMount(st.Unit, st);
        return true;
    }

    public int CycleGroup(uint unitId, int delta)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st) || st.Groups.Count == 0)
            return -1;

        int count = st.Groups.Count;
        int next = st.SelectedGroupIndex < 0
            ? 0
            : ((st.SelectedGroupIndex + delta) % count + count) % count;
        SelectGroup(unitId, next);
        return next;
    }

    public TurretAiStance CycleUnselectedStance(uint unitId)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st))
            return TurretAiStance.Defense;

        st.UnselectedStance = (TurretAiStance)(((int)st.UnselectedStance + 1) % 3);
        return st.UnselectedStance;
    }

    public WeaponInfo GetSelectedWeapon(uint unitId)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st) || st.Unit == null ||
            st.SelectedGroupIndex < 0 || st.SelectedGroupIndex >= st.Groups.Count) return null;
        WeaponStation station = FindStation(st.Unit, st.Groups[st.SelectedGroupIndex].StationIndices[0]);
        return station != null ? station.WeaponInfo : null;
    }

    public bool IsChosen(Weapon weapon)
    {
        Unit unit = weapon != null ? weapon.attachedUnit : null;
        if (unit == null || !states.TryGetValue(unit.persistentID.Id, out UnitCombatState st) ||
            st.SelectedGroupIndex < 0 || st.SelectedGroupIndex >= st.Groups.Count) return false;
        foreach (int number in st.Groups[st.SelectedGroupIndex].StationIndices)
        {
            WeaponStation station = FindStation(unit, number);
            if (station != null && station.Weapons != null && station.Weapons.Contains(weapon)) return true;
        }
        return false;
    }

    public Transform GetPreferredOpticMount(uint unitId) =>
        states.TryGetValue(unitId, out UnitCombatState st) ? st.PreferredOpticMount : null;

    public bool SupportsFireControlMap(uint unitId)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st))
            return false;

        if (st.SelectedGroupIndex >= 0 && st.SelectedGroupIndex < st.Groups.Count &&
            st.Groups[st.SelectedGroupIndex].SupportsIndirectFire)
            return true;

        for (int i = 0; i < st.Groups.Count; i++)
        {
            if (st.Groups[i].SupportsIndirectFire)
                return true;
        }
        return false;
    }

    public bool IsFireControlMapActive(uint unitId) =>
        states.TryGetValue(unitId, out UnitCombatState st) && st.FireControlMapActive;

    public bool SetFireControlMapActive(uint unitId, bool active)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st))
            return false;

        if (active && !SupportsFireControlMap(unitId))
            return false;

        st.FireControlMapActive = active;
        if (active && (st.SelectedGroupIndex < 0 || !st.Groups[st.SelectedGroupIndex].SupportsIndirectFire))
        {
            for (int i = 0; i < st.Groups.Count; i++)
            {
                if (st.Groups[i].SupportsIndirectFire)
                {
                    SelectGroup(unitId, i);
                    break;
                }
            }
        }
        return true;
    }

    public bool ToggleFireControlArc(uint unitId)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st))
            return false;
        st.FireControlHighArc = !st.FireControlHighArc;
        return st.FireControlHighArc;
    }

    public void SetFireControlArc(uint unitId, bool high)
    {
        if (states.TryGetValue(unitId, out UnitCombatState st)) st.FireControlHighArc = high;
    }

    public bool SetFireControlTarget(uint unitId, GlobalPosition worldPos, Unit clickedUnit, out string feedback)
    {
        feedback = string.Empty;
        if (!states.TryGetValue(unitId, out UnitCombatState st) || st.Unit == null)
            return false;

        GlobalPosition resolvedPos = worldPos;
        uint targetId = 0u;
        string label = "GRID TARGET";

        if (clickedUnit != null && !clickedUnit.disabled && clickedUnit != st.Unit)
        {
            FactionHQ hq = st.Unit.NetworkHQ;
            if (hq != null && clickedUnit.NetworkHQ != hq)
            {
                // Fog-of-war fair: use FactionHQ known position for hostile units
                if (hq.TryGetKnownPosition(clickedUnit, out GlobalPosition known))
                {
                    resolvedPos = known;
                    targetId = clickedUnit.persistentID.Id;
                    label = !string.IsNullOrEmpty(clickedUnit.unitName) ? clickedUnit.unitName : "TRACKED CONTACT";
                }
            }
            else
            {
                resolvedPos = clickedUnit.GlobalPosition();
                targetId = clickedUnit.persistentID.Id;
                label = clickedUnit.unitName ?? "UNIT";
            }
        }

        st.HasFireControlTarget = true;
        st.FireControlTargetPos = resolvedPos;
        st.FireControlTargetUnitId = targetId;
        st.FireControlTargetLabel = label;

        float dist = FastMath.Distance(st.Unit.GlobalPosition(), resolvedPos);
        feedback = "FC TARGET SET (" + UnitConverter.DistanceReading(dist) + ") — CLOSE MAP [B] & FIRE";
        return true;
    }

    // A mission set on a unit follows it, as far as the faction still knows where it is.
    private static Unit RefreshFireControlTarget(UnitCombatState st)
    {
        if (!st.HasFireControlTarget || st.FireControlTargetUnitId == 0u ||
            !UnitRegistry.TryGetUnit(new PersistentID { Id = st.FireControlTargetUnitId }, out Unit target) ||
            target == null || target.disabled)
            return null;

        FactionHQ hq = st.Unit.NetworkHQ;
        if (hq == null) st.FireControlTargetPos = target.GlobalPosition();
        else if (hq.TryGetKnownPosition(target, out GlobalPosition known)) st.FireControlTargetPos = known;
        return target;
    }

    public bool HasFireControlTarget(uint unitId) =>
        states.TryGetValue(unitId, out UnitCombatState st) && st.HasFireControlTarget;

    public void ClearFireControlTarget(uint unitId)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st)) return;
        st.HasFireControlTarget = false;
        st.FireControlTargetUnitId = 0u;
        st.FireControlTargetLabel = string.Empty;
    }

    public bool TryToggleRadarEmcon(uint unitId, out bool radarNowActive, out string statusMessage)
    {
        radarNowActive = false;
        statusMessage = string.Empty;

        if (!states.TryGetValue(unitId, out UnitCombatState st) || st.Unit == null)
            return false;

        Radar onboard = GetCachedOnboardRadar(st);
        if (onboard != null)
        {
            onboard.activated = !onboard.activated;
            radarNowActive = onboard.activated;
            statusMessage = onboard.activated ? "RADAR ACTIVE" : "RADAR STANDBY (EMCON)";
            return true;
        }

        if (st.Unit.radar is Radar linked && linked != null)
        {
            radarNowActive = linked.activated;
            statusMessage = linked.activated ? "LINKED RADAR ACTIVE" : "LINKED RADAR STANDBY";
            return false;
        }

        statusMessage = "NO RADAR FITTED";
        return false;
    }

    /// <summary>The unit's own radar as a wire byte: 0 none, 1 standby, 2 active.</summary>
    internal byte RadarState(uint unitId)
    {
        Radar onboard = states.TryGetValue(unitId, out UnitCombatState st) && st.Unit != null ? GetCachedOnboardRadar(st) : null;
        return onboard == null ? (byte)0 : onboard.activated ? (byte)2 : (byte)1;
    }

    // The game syncs radar on/off for aircraft only, so a joined pilot's copy takes the host's word.
    internal void SetRadarState(uint unitId, byte state)
    {
        if (state == 0 || !states.TryGetValue(unitId, out UnitCombatState st) || st.Unit == null) return;
        Radar onboard = GetCachedOnboardRadar(st);
        if (onboard != null) onboard.activated = state == 2;
    }

    public bool TryTriggerCountermeasures(uint unitId, float now, out string statusMessage)
    {
        statusMessage = string.Empty;
        if (!states.TryGetValue(unitId, out UnitCombatState st) || st.Unit == null || st.Unit.disabled)
            return false;

        if (now - st.LastCountermeasureTime < 0.35f)
            return false;

        Countermeasure cm = st.Unit.GetComponentInChildren<Countermeasure>(true);
        if (cm != null)
        {
            st.LastCountermeasureTime = now;
            cm.Fire();
            statusMessage = "COUNTERMEASURES";
            return true;
        }

        statusMessage = "NO COUNTERMEASURES";
        return false;
    }

    /// <summary>
    /// Harmony guard for <c>Turret.FixedUpdate</c>: returns true when vanilla <c>Turret.FixedUpdate</c> must be skipped
    /// (prevents the 0.35 line-868 <c>aircraft.LocalSim</c> NRE on non-aircraft manual turrets and enforces player/Hold control).
    /// </summary>
    public bool ShouldSuppressTurretFixedUpdate(Turret turret, bool autonomousPdEnabled)
    {
        if (states.Count == 0 || turret == null) return false;
        Unit owner = turret.attachedUnit;
        if (owner == null || !owner.persistentID.IsValid) return false;
        if (!states.TryGetValue(owner.persistentID.Id, out UnitCombatState st)) return false;

        // If any station on this turret is player-controlled or HoldFire, suppress vanilla Turret.FixedUpdate
        WeaponStation[] tStations = GameRefs.GroundRefs.TurretWeaponStationsRef != null
            ? GameRefs.GroundRefs.TurretWeaponStationsRef(turret)
            : null;
        if (tStations == null || tStations.Length == 0)
            return true;

        bool anyAutonomous = false;
        for (int i = 0; i < tStations.Length; i++)
        {
            WeaponStation ws = tStations[i];
            if (ws == null) continue;
            StationControlMode mode = WeaponGroupPlanner.ResolveStationControl(
                ws.Number, st.Groups, st.SelectedGroupIndex, autonomousPdEnabled, st.UnselectedStance);
            if (mode == StationControlMode.PlayerControlled)
                return true;
            if (mode == StationControlMode.AutonomousDefenseOnly || mode == StationControlMode.AutonomousEngage)
                anyAutonomous = true;
        }

        return !anyAutonomous;
    }

    /// <summary>
    /// Harmony guard for <c>FireControl</c> autonomous salvo methods: checks whether any station owned by
    /// <paramref name="fc"/> is player-controlled or held (allowing autonomous Engage / PD FireControl batteries to run!).
    /// </summary>
    public bool ShouldSuppressFireControl(FireControl fc, bool autonomousPdEnabled)
    {
        if (states.Count == 0 || fc == null) return false;
        Unit owner = GameRefs.UnitControlRefs.FireControlAttachedUnitRef != null
            ? GameRefs.UnitControlRefs.FireControlAttachedUnitRef(fc)
            : fc.GetComponentInParent<Unit>();
        if (owner == null || !owner.persistentID.IsValid) return false;
        if (!states.TryGetValue(owner.persistentID.Id, out UnitCombatState st)) return false;

        bool sawStation = false;
        if (fc.weaponStation != null)
        {
            sawStation = true;
            StationControlMode m = WeaponGroupPlanner.ResolveStationControl(
                fc.weaponStation.Number, st.Groups, st.SelectedGroupIndex, autonomousPdEnabled, st.UnselectedStance);
            if (m == StationControlMode.PlayerControlled || m == StationControlMode.HoldFire)
                return true;
        }

        if (fc.subscribedWeaponStations != null && fc.subscribedWeaponStations.Count > 0)
        {
            for (int i = 0; i < fc.subscribedWeaponStations.Count; i++)
            {
                WeaponStation ws = fc.subscribedWeaponStations[i];
                if (ws == null) continue;
                sawStation = true;
                StationControlMode m = WeaponGroupPlanner.ResolveStationControl(
                    ws.Number, st.Groups, st.SelectedGroupIndex, autonomousPdEnabled, st.UnselectedStance);
                if (m == StationControlMode.PlayerControlled || m == StationControlMode.HoldFire)
                    return true;
            }
        }

        if (!sawStation && fc.turrets != null && fc.turrets.Count > 0)
        {
            for (int i = 0; i < fc.turrets.Count; i++)
            {
                Turret t = fc.turrets[i];
                if (t == null) continue;
                if (ShouldSuppressTurretFixedUpdate(t, autonomousPdEnabled))
                    return true;
                sawStation = true;
            }
        }

        return !sawStation && st.UnselectedStance != TurretAiStance.Engage;
    }

    /// <summary>
    /// Harmony gate for <c>WeaponStation.Fire</c> when called by unselected autonomous turrets on a possessed unit.
    /// Enforces Defense vs Engage vs Hold AND prevents own-hull line-of-fire fratricide!
    /// </summary>
    public bool ShouldAllowWeaponStationFire(WeaponStation station, Unit owner, Unit target, bool autonomousPdEnabled)
    {
        if (states.Count == 0 || internalStationFire || station == null || owner == null || !owner.persistentID.IsValid)
            return true;

        if (!states.TryGetValue(owner.persistentID.Id, out UnitCombatState st))
            return true;

        StationControlMode mode = WeaponGroupPlanner.ResolveStationControl(
            station.Number, st.Groups, st.SelectedGroupIndex, autonomousPdEnabled, st.UnselectedStance);

        if (mode == StationControlMode.PlayerControlled || mode == StationControlMode.HoldFire)
            return false;

        if (mode == StationControlMode.AutonomousDefenseOnly)
        {
            if (target == null) return false;
            bool isMissileTarget = target is Missile;
            WeaponInfo info = station.WeaponInfo;
            bool airDefenseCapable = info != null && (info.effectiveness.antiAir > 0f || info.effectiveness.antiMissile > 0f);
            bool defensiveWeapon = info != null && (info.energy || (info.gun && info.targetRequirements.maxRange <= 4500f) ||
                (airDefenseCapable && !info.overHorizon && info.targetRequirements.maxRange <= 20000f));
            if (!isMissileTarget && !defensiveWeapon)
                return false;
        }

        // Own-hull safety raycast for autonomous ship/vehicle turrets
        if (st.TurretByStation.TryGetValue(station.Number, out Turret turret) && turret != null)
        {
            if (LineOfFireHitsOwnUnit(owner, turret, station, out _))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Physics-rate weapon aiming, ballistic solver, SPAAG proximity-fuse assist,
    /// and simultaneous/ripple firing for a possessed unit. Only the machine that simulates the unit fires; a joined
    /// pilot's machine runs it too, to aim its own copy of the turret and fill the sight.
    /// </summary>
    public void TickFixed(uint unitId, in SurfaceControlInput input, float now, bool ballisticLeadAssist, bool autonomousPdEnabled)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st))
            return;

        Unit unit = st.Unit;
        if (unit == null || unit.disabled)
            return;

        if (input.SelectedGroupIndex != st.SelectedGroupIndex && input.SelectedGroupIndex >= -1 && input.SelectedGroupIndex < st.Groups.Count)
            SelectGroup(unitId, input.SelectedGroupIndex);

        st.UnselectedStance = input.TurretStance;

        // Keep unselected autonomous turrets out of manual mode (and never in manual+null NRE state!)
        for (int i = 0; i < st.AllTurrets.Count; i++)
        {
            Turret t = st.AllTurrets[i];
            if (t == null) continue;
            bool suppressed = ShouldSuppressTurretFixedUpdate(t, autonomousPdEnabled);
            if (!suppressed)
            {
                if (GameRefs.UnitControlRefs.TurretManualRef != null)
                    GameRefs.UnitControlRefs.TurretManualRef(t) = false;
                if (!t.enabled) t.enabled = true;
            }
        }

        if (st.SelectedGroupIndex < 0 || st.SelectedGroupIndex >= st.Groups.Count)
        {
            StopAllContinuousFiring(st);
            st.HasLastSolution = false;
            return;
        }

        WeaponGroup group = st.Groups[st.SelectedGroupIndex];
        WeaponStation leadStation = FindStation(unit, group.StationIndices[0]);
        if (leadStation == null || leadStation.WeaponInfo == null)
        {
            StopAllContinuousFiring(st);
            return;
        }

        // Resolve locked target (hard lock, FireControl map target, or SPAAG 15-deg proximity-fuse soft assist)
        Unit fcUnit = RefreshFireControlTarget(st);
        Unit lockedTarget = null;
        if (input.TargetPersistentId != 0u &&
            UnitRegistry.TryGetUnit(new PersistentID { Id = input.TargetPersistentId }, out Unit resolved) &&
            resolved != null && !resolved.disabled)
        {
            lockedTarget = resolved;
        }
        else
        {
            lockedTarget = fcUnit;
        }

        Vector3 aimRayDir = input.HasAimDir
            ? new Vector3(input.AimDirX, input.AimDirY, input.AimDirZ).normalized
            : unit.transform.forward;

        st.LastLockedTarget = lockedTarget;

        // Determine aim point & solve ballistic drop/lead (FC target stays active after closing map with [B] until Cancel!)
        bool usingFireControl = st.HasFireControlTarget && group.SupportsIndirectFire;
        Vector3 targetPointWorld;
        Vector3 targetVelWorld = Vector3.zero;
        bool hasWorldTarget = false;

        if (usingFireControl)
        {
            targetPointWorld = st.FireControlTargetPos.ToLocalPosition();
            // A lost contact is a fixed last-known point: no lead from where it really goes.
            if (fcUnit != null && fcUnit.rb != null &&
                (unit.NetworkHQ == null || unit.NetworkHQ.IsTargetBeingTracked(fcUnit)))
                targetVelWorld = fcUnit.rb.linearVelocity;
            hasWorldTarget = true;
        }
        else if (lockedTarget != null && ballisticLeadAssist)
        {
            FactionHQ hq = unit.NetworkHQ;
            if (hq != null && lockedTarget.NetworkHQ != hq && hq.TryGetKnownPosition(lockedTarget, out GlobalPosition knownPos))
                targetPointWorld = knownPos.ToLocalPosition();
            else
                targetPointWorld = lockedTarget.transform.position;

            targetVelWorld = lockedTarget.rb != null ? lockedTarget.rb.linearVelocity : Vector3.zero;
            hasWorldTarget = true;
        }
        else if (input.HasAimPoint)
        {
            targetPointWorld = new Vector3(input.AimPointX, input.AimPointY, input.AimPointZ);
            hasWorldTarget = true;
        }
        else
        {
            targetPointWorld = unit.transform.position + aimRayDir * Mathf.Max(leadStation.WeaponInfo.targetRequirements.maxRange * 0.5f, 2000f);
        }

        st.LastAimWorldPoint = targetPointWorld;
        st.HasLastAimWorldPoint = hasWorldTarget;

        // Solve ballistic aim direction for lead station/turret
        Vector3 desiredAimDir = aimRayDir;
        st.TurretByStation.TryGetValue(leadStation.Number, out Turret leadTurret);
        Vector3 muzzlePos = GetStationMuzzlePosition(unit, leadStation, leadTurret);
        bool hasAmmo = GetGroupAmmo(unit, group, out _, out bool anyReloading) > 0;
        bool isStowed = IsStowed(unit, leadTurret);

        if ((leadStation.WeaponInfo.gun || group.Category == WeaponGroupCategory.Artillery) &&
            ballisticLeadAssist && leadStation.WeaponInfo.muzzleVelocity > 10f && hasWorldTarget)
        {
            TurretEnvelope env = BuildTurretEnvelope(unit, leadTurret, leadStation.WeaponInfo);
            BallisticSolution sol = BallisticSolver.Solve(
                new Vec3(muzzlePos.x, muzzlePos.y, muzzlePos.z),
                leadStation.WeaponInfo.muzzleVelocity,
                new Vec3(targetPointWorld.x, targetPointWorld.y, targetPointWorld.z),
                new Vec3(targetVelWorld.x, targetVelWorld.y, targetVelWorld.z),
                in env,
                Scalar.Pull * MathF.Max(leadStation.WeaponInfo.gravMult, 0f),
                MathF.Max(leadStation.WeaponInfo.dragCoef, 0f),
                preferHighArc: usingFireControl && st.FireControlHighArc,
                allowArcFallback: !usingFireControl,
                hasAmmo: hasAmmo,
                reloading: anyReloading,
                stowed: isStowed,
                shooterVel: OwnVelocity(unit));

            st.LastSolution = sol;
            st.HasLastSolution = true;
            if (sol.AimDirection.SqrLength > 1e-6f)
                desiredAimDir = new Vector3(sol.AimDirection.X, sol.AimDirection.Y, sol.AimDirection.Z).normalized;
        }
        else
        {
            Vector3 directDelta = targetPointWorld - muzzlePos;
            float range = directDelta.magnitude;
            if (range > 1f && hasWorldTarget)
                desiredAimDir = directDelta / range;

            BallisticStatus status = isStowed ? BallisticStatus.Stowed
                : !hasAmmo ? BallisticStatus.NoAmmo
                : anyReloading ? BallisticStatus.Reloading
                : (leadStation.WeaponInfo.targetRequirements.maxRange > 0f && range > leadStation.WeaponInfo.targetRequirements.maxRange
                    ? BallisticStatus.OutOfRange
                    : (lockedTarget != null ? BallisticStatus.LeadSolution : BallisticStatus.Ready));

            st.LastSolution = new BallisticSolution(
                status,
                new Vec3(desiredAimDir.x, desiredAimDir.y, desiredAimDir.z),
                new Vec3(targetPointWorld.x, targetPointWorld.y, targetPointWorld.z),
                0f,
                range,
                0f,
                0f,
                false,
                status == BallisticStatus.Ready || status == BallisticStatus.LeadSolution);
            st.HasLastSolution = true;
        }

        // Aim every turret in the selected group directly via AimTurret(Vector3) — completely avoids 0.35 Turret.FixedUpdate NRE!
        // Compute per-turret parallax aim vectors scaled by target range so multi-turret ships/cruisers (Kolos fore+aft)
        // and wide-pod mechs (MW-9 / QP-4 GroundGunAlternator) converge cleanly on the aimed point!
        // Track own-hull blockage PER station so bow turrets still fire fore when aft turrets are masked by the bridge!
        float leadRange = st.HasLastSolution && st.LastSolution.RangeMeters > 10f
            ? Mathf.Clamp(st.LastSolution.RangeMeters, 25f, 45000f)
            : Mathf.Clamp((targetPointWorld - muzzlePos).magnitude, 25f, 45000f);

        int totalStations = group.StationIndices.Length;
        int blockedCount = 0;
        float blockedDist = 0f;
        bool anyInArc = false;
        int bestDisplayScore = -1;
        BallisticSolution bestSolution = st.LastSolution;
        Turret bestDisplayTurret = leadTurret;

        for (int i = 0; i < totalStations; i++)
        {
            int stNum = group.StationIndices[i];
            WeaponStation station = stNum == leadStation.Number ? leadStation : FindStation(unit, stNum);
            if (!st.TurretByStation.TryGetValue(stNum, out Turret turret) || turret == null)
            {
                st.BlockedStations[stNum] = false;
                st.OutOfArcStations[stNum] = false;
                anyInArc = true;
                continue;
            }

            Vector3 stationAimVec = ComputeStationAimVector(
                unit,
                station,
                turret,
                group,
                stNum == leadStation.Number,
                desiredAimDir,
                leadRange,
                hasWorldTarget,
                targetPointWorld,
                targetVelWorld,
                ballisticLeadAssist,
                usingFireControl,
                st.FireControlHighArc,
                hasAmmo,
                anyReloading,
                in st.LastSolution,
                out BallisticSolution stSol);
            bool stowed = IsStowed(unit, turret);
            if (!stowed && !group.FiresWithoutAiming && GameRefs.AircraftRefs.TurretAimTurretPosFn != null)
            {
                try
                {
                    GameRefs.AircraftRefs.TurretAimTurretPosFn(turret, stationAimVec);
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("UnitControl.AimTurret", ex);
                }
            }

            // Own-hull safety raycast + weapon Safety control per station (vertical VLS cells launch straight up)
            float bDist = 0f;
            bool blocked = !group.FiresWithoutAiming && LineOfFireHitsOwnUnit(unit, turret, station, out bDist);
            if (blocked)
            {
                blockedCount++;
                blockedDist = bDist;
            }
            st.BlockedStations[stNum] = blocked;

            bool outOfArc = !group.FiresWithoutAiming && !stSol.WithinEnvelope &&
                stSol.Status == BallisticStatus.ElevationLimit;
            st.OutOfArcStations[stNum] = totalStations > 1 && outOfArc;
            if (!outOfArc)
                anyInArc = true;

            int score = (!blocked && !outOfArc && stSol.WithinEnvelope) ? 3
                : (!outOfArc && stSol.WithinEnvelope) ? 2
                : (!blocked ? 1 : 0);
            if (score > bestDisplayScore)
            {
                bestDisplayScore = score;
                bestSolution = stSol;
                bestDisplayTurret = turret;
            }

            if (GameRefs.UnitControlRefs.TurretAimSafetyWeaponRef != null)
            {
                Weapon safetyWep = GameRefs.UnitControlRefs.TurretAimSafetyWeaponRef(turret);
                if (safetyWep != null)
                {
                    // Allow manual firing cleanly unless this turret's barrel would shoot own hull or turret is stowed
                    safetyWep.Safety = blocked || stowed;
                }
            }
        }

        // Only suppress out-of-arc turrets in multi-turret groups when at least one turret can bear on target
        if (totalStations > 1 && !anyInArc)
        {
            for (int i = 0; i < totalStations; i++)
                st.OutOfArcStations[group.StationIndices[i]] = false;
        }

        if (bestDisplayScore >= 0)
        {
            st.LastSolution = bestSolution;
            st.ActiveDisplayTurret = bestDisplayTurret;
        }

        bool allBlocked = totalStations > 0 && blockedCount >= totalStations;
        st.LastShotBlocked = allBlocked;
        st.LastBlockedDistance = allBlocked ? blockedDist : 0f;

        if (!unit.LocalSim) return;

        // Fire scheduling via WeaponGroupPlanner (simultaneous guns OR 0.40s VLS/SAM ripple fire!)
        bool allowFire = input.FireHeld && !allBlocked && !isStowed;
        if (!allowFire)
        {
            StopAllContinuousFiring(st);
            return;
        }

        int fireCount = WeaponGroupPlanner.ScheduleFire(
            group,
            ref st.RippleState,
            now,
            true,
            input.RippleFire || group.RippleIntervalSeconds > 0f,
            stNum => IsStationReadyToFire(unit, st, stNum),
            scratchFireStations);
        if (fireCount <= 0) return;

        // Who the shot is for, looked up only now that something fires: both searches walk every tracked unit.
        Unit fireTarget = lockedTarget;
        // SPAAG 15-degree proximity-fuse soft-assist when aiming AA guns without a hard lock
        if (fireTarget == null && group.Category == WeaponGroupCategory.Autocannon &&
            leadStation.WeaponInfo.effectiveness.antiAir > 0f)
        {
            fireTarget = FindSpaagProximityAssistTarget(unit, aimRayDir, leadStation.WeaponInfo.targetRequirements.maxRange);
        }
        // Soft target fallback for guided missiles/drones when the player aims directly at a hostile unit without pressing Select
        if (fireTarget == null && !leadStation.WeaponInfo.gun && !leadStation.WeaponInfo.energy)
        {
            fireTarget = FindMissileSoftLockTarget(
                unit,
                aimRayDir,
                usingFireControl,
                targetPointWorld,
                leadStation.WeaponInfo.targetRequirements.maxRange);
        }

        for (int i = 0; i < fireCount; i++)
        {
            int stNum = scratchFireStations[i];
            WeaponStation ws = FindStation(unit, stNum);
            if (ws == null) continue;

            // SetTarget on every weapon so 0.35 Gun proximityFuseTarget / guided shells & Laser.currentTarget bind cleanly!
            if (ws.Weapons != null)
            {
                for (int w = 0; w < ws.Weapons.Count; w++)
                {
                    Weapon wep = ws.Weapons[w];
                    if (wep != null)
                    {
                        wep.Safety = false;
                        wep.SetTarget(fireTarget);
                    }
                }
            }

            internalStationFire = true;
            try
            {
                ws.Fire(unit, fireTarget);
                if (ws.WeaponInfo != null && ws.WeaponInfo.fireInterval == 0f && !st.ContinuousFiringStations.Contains(stNum))
                    st.ContinuousFiringStations.Add(stNum);
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("UnitControl.StationFire", ex);
            }
            finally
            {
                internalStationFire = false;
            }
        }
    }

    public void FillHudSnapshot(uint unitId, UnitHudSnapshot snap, bool autonomousPdEnabled, float now)
    {
        if (!states.TryGetValue(unitId, out UnitCombatState st) || st.Unit == null)
            return;

        Unit unit = st.Unit;
        snap.SelectedGroupIndex = st.SelectedGroupIndex;
        snap.UnselectedStance = st.UnselectedStance;
        snap.AutonomousPdEnabled = autonomousPdEnabled;

        // Radar / EMCON status (checked before slots so onboard naval radars count as RadarLinked)
        Radar onboard = GetCachedOnboardRadar(st);
        Radar activeRadar = onboard != null ? onboard : (unit.radar as Radar);
        bool radarOnline = activeRadar != null && activeRadar.activated && activeRadar.enabled;

        // Weapon slots (zero alloc!)
        int slotCount = Math.Min(st.Groups.Count, UnitHudSnapshot.MaxWeaponSlots);
        snap.WeaponSlotCount = slotCount;
        float selectedReload01 = 1f;

        for (int i = 0; i < slotCount; i++)
        {
            WeaponGroup g = st.Groups[i];
            int ammo = GetGroupAmmo(unit, g, out int maxAmmo, out bool reloading);
            float reload01 = GetGroupReload01(unit, g, reloading);
            bool ready = ammo > 0 && !reloading && AnyStationReady(unit, g);
            bool selected = i == st.SelectedGroupIndex;
            if (selected) selectedReload01 = reload01;

            StationControlMode mode = WeaponGroupPlanner.ResolveStationControl(
                selected, g.IsDefensivePd, g.IsTurretGroup, autonomousPdEnabled, st.UnselectedStance);

            snap.WeaponSlots[i] = new WeaponGroupHudSlot
            {
                GroupIndex = i,
                Name = g.DisplayName,
                Category = g.Category,
                Ammo = ammo,
                MaxAmmo = maxAmmo,
                Reload01 = reload01,
                Reloading = reloading,
                Ready = ready,
                IsSelected = selected,
                IsAutonomousPd = !selected && mode == StationControlMode.AutonomousDefenseOnly && g.IsDefensivePd,
                Stance = st.UnselectedStance,
                StationCount = g.StationIndices.Length,
                RequiresRadar = g.RequiresRadar,
                RadarLinked = radarOnline || unit.radar != null,
            };
        }

        snap.ReloadProgress01 = selectedReload01;

        // Active turret orientation (hull-relative azimuth & elevation)
        Turret activeTurret = GetSelectedTurret(st);
        if (activeTurret != null)
        {
            snap.HasTurret = true;
            Transform elevTf = GetTurretElevationTransform(activeTurret);
            Vector3 boreWorld = elevTf != null ? elevTf.forward : activeTurret.transform.forward;
            Vector3 hullFwd = unit.transform.forward;
            Vector3 hullUp = unit.transform.up;
            Vector3 boreHoriz = Vector3.ProjectOnPlane(boreWorld, hullUp);
            float az = boreHoriz.sqrMagnitude > 1e-5f
                ? Vector3.SignedAngle(Vector3.ProjectOnPlane(hullFwd, hullUp), boreHoriz, hullUp)
                : 0f;
            float elev = Mathf.Asin(Mathf.Clamp(Vector3.Dot(boreWorld.normalized, hullUp), -1f, 1f)) * Mathf.Rad2Deg;

            snap.HullRelativeTurretAzimuthDeg = az;
            snap.TurretElevationDeg = elev;
            snap.BoreDirection = new Vec3(boreWorld.x, boreWorld.y, boreWorld.z);

            Vector3 muzzle = elevTf != null ? elevTf.position : activeTurret.transform.position;
            float projRange = st.HasLastSolution && st.LastSolution.RangeMeters > 5f ? st.LastSolution.RangeMeters : 1500f;
            Vector3 borePt = muzzle + boreWorld.normalized * projRange;
            if (TryShellPoint(st, unit, activeTurret, boreWorld, out Vector3 shellPt)) borePt = shellPt;
            snap.BorePoint = new Vec3(borePt.x, borePt.y, borePt.z);
            snap.HasBorePoint = true;
        }

        // Ballistic status & points
        if (st.HasLastSolution)
        {
            snap.BallisticStatus = st.LastShotBlocked ? BallisticStatus.Blocked : st.LastSolution.Status;
            snap.BlockedDistanceMeters = st.LastShotBlocked ? st.LastBlockedDistance : 0f;
            snap.LeadPoint = st.LastSolution.LeadPoint;
            snap.HasLeadPoint = st.LastSolution.Status == BallisticStatus.LeadSolution || st.LastSolution.Status == BallisticStatus.Ready;
            snap.ImpactRangeMeters = st.LastSolution.RangeMeters;
            snap.FlightTimeSeconds = st.LastSolution.FlightTimeSeconds;
        }
        snap.AimPoint = new Vec3(st.LastAimWorldPoint.x, st.LastAimWorldPoint.y, st.LastAimWorldPoint.z);
        snap.HasAimPoint = st.HasLastAimWorldPoint;

        // Radar / EMCON status (respects stowed deployable radars where enabled == false)
        snap.HasOnboardRadar = onboard != null;
        snap.HasLinkedRadar = onboard == null && activeRadar != null;
        if (activeRadar != null)
        {
            snap.RadarActive = radarOnline;
            snap.RadarJammed = activeRadar.IsJammed();
            if (GameRefs.UnitControlRefs.RadarGuidedMissilesRef != null)
            {
                List<Missile> guided = GameRefs.UnitControlRefs.RadarGuidedMissilesRef(activeRadar);
                if (guided != null) snap.RadarGuidingCount = guided.Count;
            }
        }

        // Locked target info
        Unit locked = st.LastLockedTarget;
        if (locked != null && !locked.disabled)
        {
            snap.HasLockedTarget = true;
            snap.LockedTargetId = locked.persistentID.Id;
            snap.LockedTargetName = locked.unitName ?? string.Empty;
            Vector3 delta = locked.transform.position - unit.transform.position;
            float dist = delta.magnitude;
            snap.LockedTargetRangeMeters = dist;
            snap.LockedTargetBearingDeg = Vec3.HeadingDeg(new Vec3(delta.x, 0f, delta.z));
            Vector3 relVel = (unit.rb != null ? unit.rb.linearVelocity : Vector3.zero) -
                             (locked.rb != null ? locked.rb.linearVelocity : Vector3.zero);
            snap.LockedTargetClosureMps = dist > 1f ? Vector3.Dot(relVel, delta / dist) : 0f;
            snap.LockedTargetRadarTracked = unit.NetworkHQ != null && unit.NetworkHQ.IsTargetBeingTracked(locked);
        }

        // Incoming missile / RWR scan (throttled 4Hz, zero alloc)
        if (now - st.LastThreatScanTime >= 0.25f)
        {
            st.LastThreatScanTime = now;
            ScanIncomingMissiles(unit, st);
        }
        snap.IncomingThreatCount = st.CachedThreatCount;
        snap.ClosestThreatBearingDeg = st.CachedClosestThreatBearing;
        snap.ClosestThreatRangeMeters = st.CachedClosestThreatRange;
        snap.HasThreatBearing = st.CachedHasThreatBearing;

        // Fire Control map snapshot
        bool fcSupported = SupportsFireControlMap(unitId);
        snap.FireControlMap.Supported = fcSupported;
        snap.FireControlMap.Active = st.FireControlMapActive;
        snap.FireControlMap.HighArcSelected = st.FireControlHighArc;
        if (fcSupported && st.SelectedGroupIndex >= 0 && st.SelectedGroupIndex < st.Groups.Count)
        {
            WeaponGroup sel = st.Groups[st.SelectedGroupIndex];
            WeaponStation ws = FindStation(unit, sel.StationIndices[0]);
            if (ws != null && ws.WeaponInfo != null)
            {
                if (ws.WeaponInfo.gun && ws.WeaponInfo.muzzleVelocity > 10f)
                {
                    Turret t = GetSelectedTurret(st);
                    var minRef = GameRefs.GroundRefs.TurretMinElevationRef;
                    var maxRef = GameRefs.GroundRefs.TurretMaxElevationRef;
                    float minE = t != null && minRef != null ? minRef(t) : 0f;
                    float maxE = t != null && maxRef != null ? maxRef(t) : 75f;
                    IndirectRangeBand band = BallisticSolver.ComputeIndirectRangeBand(
                        ws.WeaponInfo.muzzleVelocity, minE, maxE,
                        Scalar.Pull * MathF.Max(ws.WeaponInfo.gravMult, 0.01f),
                        ws.WeaponInfo.targetRequirements.minRange,
                        ws.WeaponInfo.targetRequirements.maxRange,
                        preferHighArc: st.FireControlHighArc);
                    snap.FireControlMap.MinRangeMeters = band.MinRangeMeters;
                    snap.FireControlMap.MaxRangeMeters = band.MaxRangeMeters;
                }
                else
                {
                    snap.FireControlMap.MinRangeMeters = ws.WeaponInfo.targetRequirements.minRange;
                    snap.FireControlMap.MaxRangeMeters = ws.WeaponInfo.targetRequirements.maxRange;
                }
            }
        }
        // Also here: TickFixed stops early with no weapon group selected.
        RefreshFireControlTarget(st);
        if (st.HasFireControlTarget)
        {
            Vector3 lp = st.FireControlTargetPos.ToLocalPosition();
            snap.FireControlMap.HasAimPoint = true;
            snap.FireControlMap.AimPoint = new Vec3(lp.x, lp.y, lp.z);
            snap.FireControlMap.RangeMeters = st.HasLastSolution ? st.LastSolution.RangeMeters : FastMath.Distance(unit.GlobalPosition(), st.FireControlTargetPos);
            snap.FireControlMap.FlightTimeSeconds = st.HasLastSolution ? st.LastSolution.FlightTimeSeconds : 0f;
            snap.FireControlMap.ElevationDeg = st.HasLastSolution ? st.LastSolution.ElevationDeg : 0f;
            snap.FireControlMap.Status = st.HasLastSolution ? st.LastSolution.Status : BallisticStatus.Ready;
            snap.FireControlMap.TargetLabel = st.FireControlTargetLabel;
        }
    }

    public void PruneInvalid()
    {
        if (states.Count == 0) return;
        scratchDead.Clear();
        foreach (KeyValuePair<uint, UnitCombatState> kv in states)
        {
            if (kv.Value.Unit == null || kv.Value.Unit.disabled)
                scratchDead.Add(kv.Key);
        }
        for (int i = 0; i < scratchDead.Count; i++)
            Detach(scratchDead[i]);
    }

    public void Clear()
    {
        scratchDead.Clear();
        foreach (uint id in states.Keys) scratchDead.Add(id);
        for (int i = 0; i < scratchDead.Count; i++) Detach(scratchDead[i]);
        states.Clear();
        scratchDead.Clear();
    }

    private void StopAllContinuousFiring(UnitCombatState st)
    {
        if (st.Unit == null || st.ContinuousFiringStations.Count == 0)
            return;

        for (int i = 0; i < st.ContinuousFiringStations.Count; i++)
        {
            try { st.Unit.SetFiringState(st.ContinuousFiringStations[i], false); }
            catch (Exception ex) { ModLog.WarnOnce("UnitControl.StopFiringState", ex); }
        }
        st.ContinuousFiringStations.Clear();
    }

    private bool LineOfFireHitsOwnUnit(Unit owner, Turret turret, WeaponStation station, out float hitDistance)
    {
        hitDistance = 0f;
        if (owner == null || turret == null) return false;
        if (GameRefs.UnitControlRefs.TurretFiresWithoutAimingRef != null &&
            GameRefs.UnitControlRefs.TurretFiresWithoutAimingRef(turret))
            return false;

        TryGetStationMuzzleRay(owner, station, turret, out Vector3 muzzlePos, out Vector3 muzzleDir, out bool exactMuzzle);
        float forwardClearance = exactMuzzle ? 0.35f : 1.5f;
        float castRadius = exactMuzzle ? 0.15f : 0.25f;
        Vector3 origin = muzzlePos + muzzleDir * forwardClearance;
        // An armoured train is far longer than its radius says, and in a curve its own cars stand beside it.
        float ownSize = Mathf.Max(owner.maxRadius * 2f, owner.definition != null ? owner.definition.length : 0f);
        float checkDist = Mathf.Clamp(ownSize, 8f, 160f);

        // Ignore colliders belonging to this turret's own UnitPart (mantlet/housing/arms/box) so
        // recessed pivots (MW-9 torso, LDC-8 box, Kolos turret house) never false-block their own muzzles,
        // while hull/superstructure/bridge/cab colliders still accurately block fratricide shots!
        UnitPart turretPart = turret.GetComponentInParent<UnitPart>();
        bool ignoreTurretPart = turretPart != null && turretPart.transform != owner.transform;

        int hits = Physics.SphereCastNonAlloc(origin, castRadius, muzzleDir, hullHits, checkDist, ~(int)PhysicsLayers.ExclusionZonesMask);
        for (int i = 0; i < hits; i++)
        {
            Collider col = hullHits[i].collider;
            if (col == null) continue;
            if (IsDescendantOf(col.transform, turret.transform)) continue;
            if (ignoreTurretPart && col.GetComponent<UnitPart>() == turretPart) continue;
            IDamageable dmg = col.GetComponent<IDamageable>();
            if (dmg == null) continue;
            Unit hitUnit = dmg.GetUnit();
            if (hitUnit != null && hitUnit == owner)
            {
                hitDistance = hullHits[i].distance + forwardClearance;
                return true;
            }
        }
        return false;
    }

    private static Vector3 ComputeStationAimVector(
        Unit unit,
        WeaponStation station,
        Turret turret,
        WeaponGroup group,
        bool isLeadStation,
        Vector3 leadAimDir,
        float leadRange,
        bool hasWorldTarget,
        Vector3 targetPointWorld,
        Vector3 targetVelWorld,
        bool ballisticLeadAssist,
        bool usingFireControl,
        bool fireControlHighArc,
        bool hasAmmo,
        bool anyReloading,
        in BallisticSolution leadSolution,
        out BallisticSolution stationSolution)
    {
        stationSolution = leadSolution;
        if (isLeadStation || !hasWorldTarget || station == null || station.WeaponInfo == null)
            return leadAimDir * leadRange;

        Vector3 stMuzzle = GetStationMuzzlePosition(unit, station, turret);
        WeaponInfo info = station.WeaponInfo;
        if ((info.gun || group.Category == WeaponGroupCategory.Artillery) &&
            ballisticLeadAssist && info.muzzleVelocity > 10f)
        {
            TurretEnvelope env = BuildTurretEnvelope(unit, turret, info);
            bool stowed = IsStowed(unit, turret);
            BallisticSolution sol = BallisticSolver.Solve(
                new Vec3(stMuzzle.x, stMuzzle.y, stMuzzle.z),
                info.muzzleVelocity,
                new Vec3(targetPointWorld.x, targetPointWorld.y, targetPointWorld.z),
                new Vec3(targetVelWorld.x, targetVelWorld.y, targetVelWorld.z),
                in env,
                Scalar.Pull * MathF.Max(info.gravMult, 0f),
                MathF.Max(info.dragCoef, 0f),
                preferHighArc: usingFireControl && fireControlHighArc,
                allowArcFallback: !usingFireControl,
                hasAmmo: hasAmmo,
                reloading: anyReloading,
                stowed: stowed,
                shooterVel: OwnVelocity(unit));
            stationSolution = sol;
            if (sol.AimDirection.SqrLength > 1e-6f)
            {
                Vector3 dir = new Vector3(sol.AimDirection.X, sol.AimDirection.Y, sol.AimDirection.Z).normalized;
                float rng = sol.RangeMeters > 10f ? Mathf.Clamp(sol.RangeMeters, 25f, 45000f) : leadRange;
                return dir * rng;
            }
        }

        Vector3 delta = targetPointWorld - stMuzzle;
        float dist = delta.magnitude;
        if (dist > 1f)
            return (delta / dist) * Mathf.Clamp(dist, 25f, 45000f);

        return leadAimDir * leadRange;
    }

    private static Unit FindMissileSoftLockTarget(
        Unit unit,
        Vector3 aimRayDir,
        bool usingFireControl,
        Vector3 targetPointWorld,
        float maxRange)
    {
        FactionHQ hq = unit.NetworkHQ;
        if (hq == null || hq.trackingDatabase == null) return null;

        float rangeCap = maxRange > 50f ? maxRange : 30000f;
        Vector3 origin = unit.transform.position;
        Vector3 dir = aimRayDir.sqrMagnitude > 1e-6f ? aimRayDir.normalized : unit.transform.forward;
        float minCos = Mathf.Cos(6f * Mathf.Deg2Rad);

        Unit best = null;
        float bestScore = usingFireControl ? 250f * 250f : minCos;

        foreach (KeyValuePair<PersistentID, TrackingInfo> kv in hq.trackingDatabase)
        {
            TrackingInfo ti = kv.Value;
            if (ti == null || !ti.TryGetUnit(out Unit u) || u == null || u.disabled || u == unit || u.NetworkHQ == hq)
                continue;

            Vector3 pos = hq.TryGetKnownPosition(u, out GlobalPosition kp) ? kp.ToLocalPosition() : u.transform.position;
            Vector3 toUnit = pos - origin;
            float dist = toUnit.magnitude;
            if (dist < 15f || dist > rangeCap) continue;

            if (usingFireControl)
            {
                float dSq = (pos - targetPointWorld).sqrMagnitude;
                if (dSq < bestScore)
                {
                    bestScore = dSq;
                    best = u;
                }
            }
            else
            {
                float c = Vector3.Dot(toUnit / dist, dir);
                if (c > bestScore)
                {
                    bestScore = c;
                    best = u;
                }
            }
        }
        return best;
    }

    private static bool TryGetStationMuzzleRay(
        Unit unit,
        WeaponStation ws,
        Turret turret,
        out Vector3 position,
        out Vector3 direction,
        out bool fromExactMuzzle)
    {
        if (ws != null && ws.Weapons != null)
        {
            for (int i = 0; i < ws.Weapons.Count; i++)
            {
                Weapon w = ws.Weapons[i];
                if (w == null) continue;
                if (w is Gun gun && GameRefs.GroundRefs.GunMuzzlesRef != null)
                {
                    Transform[] muzzles = GameRefs.GroundRefs.GunMuzzlesRef(gun);
                    if (muzzles != null && muzzles.Length > 0)
                    {
                        for (int m = 0; m < muzzles.Length; m++)
                        {
                            if (muzzles[m] != null)
                            {
                                position = muzzles[m].position;
                                direction = muzzles[m].forward;
                                fromExactMuzzle = true;
                                return true;
                            }
                        }
                    }
                }
                if (w is MissileLauncher ml && GameRefs.GroundRefs.LauncherLaunchTransformsRef != null)
                {
                    Transform[] cells = GameRefs.GroundRefs.LauncherLaunchTransformsRef(ml);
                    if (cells != null && cells.Length > 0)
                    {
                        for (int c = 0; c < cells.Length; c++)
                        {
                            if (cells[c] != null)
                            {
                                position = cells[c].position;
                                direction = cells[c].forward;
                                fromExactMuzzle = true;
                                return true;
                            }
                        }
                    }
                }
                if (w is Laser laser)
                {
                    position = laser.transform.position;
                    direction = laser.transform.forward;
                    fromExactMuzzle = true;
                    return true;
                }
            }
        }

        Transform elevTf = GetTurretElevationTransform(turret);
        Transform src = elevTf != null ? elevTf : (turret != null ? turret.transform : unit.transform);
        position = src.position;
        direction = src.forward;
        fromExactMuzzle = false;
        return true;
    }

    private static bool IsDescendantOf(Transform candidate, Transform root)
    {
        for (Transform t = candidate; t != null; t = t.parent)
            if (t == root) return true;
        return false;
    }

    private Unit FindSpaagProximityAssistTarget(Unit unit, Vector3 aimRayDir, float maxRange)
    {
        FactionHQ hq = unit.NetworkHQ;
        if (hq == null || hq.trackingDatabase == null || maxRange <= 0f)
            return null;

        int count = 0;
        foreach (KeyValuePair<PersistentID, TrackingInfo> kv in hq.trackingDatabase)
        {
            if (count >= MaxProxCandidates) break;
            TrackingInfo ti = kv.Value;
            if (ti == null || !ti.TryGetUnit(out Unit candidate) || candidate == null || candidate.disabled)
                continue;
            if (candidate.NetworkHQ == hq)
                continue;

            bool isMissile = candidate is Missile;
            bool isAircraft = candidate is Aircraft;
            if (!isMissile && !isAircraft)
                continue;

            Vector3 pos = candidate.transform.position;
            Vector3 vel = candidate.rb != null ? candidate.rb.linearVelocity : Vector3.zero;
            proxBuffer[count++] = new ProxFuseCandidate(
                candidate.persistentID.Id,
                new Vec3(pos.x, pos.y, pos.z),
                new Vec3(vel.x, vel.y, vel.z),
                isMissile,
                isAircraft);
        }

        if (count == 0) return null;
        Vector3 origin = unit.transform.position;
        int bestIdx = BallisticSolver.SelectSpaagProximityAssist(
            new Vec3(origin.x, origin.y, origin.z),
            new Vec3(aimRayDir.x, aimRayDir.y, aimRayDir.z),
            maxRange,
            proxBuffer,
            count,
            BallisticSolver.DefaultSpaagConeDeg);

        if (bestIdx < 0) return null;
        return UnitRegistry.TryGetUnit(new PersistentID { Id = proxBuffer[bestIdx].UnitId }, out Unit picked) ? picked : null;
    }

    private static void ScanIncomingMissiles(Unit unit, UnitCombatState st)
    {
        int threatCount = 0;
        float closestDistSq = float.MaxValue;
        float closestBearing = 0f;
        bool hasBearing = false;

        FactionHQ hq = unit.NetworkHQ;
        if (hq != null && hq.trackingDatabase != null)
        {
            Vector3 myPos = unit.transform.position;
            foreach (KeyValuePair<PersistentID, TrackingInfo> kv in hq.trackingDatabase)
            {
                TrackingInfo ti = kv.Value;
                if (ti == null || !ti.TryGetUnit(out Unit u) || u == null || u.disabled)
                    continue;
                if (u is not Missile missile || missile.NetworkHQ == hq)
                    continue;

                Vector3 delta = missile.transform.position - myPos;
                float distSq = delta.sqrMagnitude;
                if (distSq > 25000f * 25000f || distSq < 1f)
                    continue;

                // Check if missile is closing toward our unit
                Vector3 mVel = missile.rb != null ? missile.rb.linearVelocity : missile.transform.forward * 300f;
                float closing = Vector3.Dot(mVel.normalized, (-delta).normalized);
                if (closing < 0.72f)
                    continue;

                threatCount++;
                if (distSq < closestDistSq)
                {
                    closestDistSq = distSq;
                    closestBearing = Vec3.HeadingDeg(new Vec3(delta.x, 0f, delta.z));
                    hasBearing = true;
                }
            }
        }

        st.CachedThreatCount = threatCount;
        st.CachedClosestThreatBearing = closestBearing;
        st.CachedClosestThreatRange = hasBearing ? Mathf.Sqrt(closestDistSq) : 0f;
        st.CachedHasThreatBearing = hasBearing;
    }

    private static TurretEnvelope BuildTurretEnvelope(Unit unit, Turret turret, WeaponInfo info)
    {
        if (turret == null)
            return TurretEnvelope.Unrestricted(info.targetRequirements.maxRange, info.targetRequirements.minRange);

        Transform parent = turret.transform.parent != null ? turret.transform.parent : unit.transform;
        Vector3 fwd = parent.forward;
        Vector3 up = parent.up;
        Vector3 pos = turret.transform.position;
        var minRef = GameRefs.GroundRefs.TurretMinElevationRef;
        var maxRef = GameRefs.GroundRefs.TurretMaxElevationRef;
        var travRef = GameRefs.GroundRefs.TurretTraverseRangeRef;
        float minElev = minRef != null ? minRef(turret) : -10f;
        float maxElev = maxRef != null ? maxRef(turret) : 80f;
        float travRange = travRef != null ? travRef(turret) : 360f;

        return new TurretEnvelope
        {
            MountOrigin = new Vec3(pos.x, pos.y, pos.z),
            MountForward = new Vec3(fwd.x, fwd.y, fwd.z),
            MountUp = new Vec3(up.x, up.y, up.z),
            MinElevationDeg = minElev,
            MaxElevationDeg = maxElev,
            MaxTraverseDeg = travRange >= 359f ? 180f : travRange,
            MinRangeMeters = info.targetRequirements.minRange,
            MaxRangeMeters = info.targetRequirements.maxRange,
        };
    }

    private static Transform FindPreferredOpticMount(Unit unit, UnitCombatState st)
    {
        if (unit == null) return null;

        Turret selectedTurret = GetSelectedTurret(st);
        if (selectedTurret != null)
        {
            // Prefer turret's own TargetDetector scanner transform, else elevationTransform
            List<TargetDetector> detectors = GameRefs.GroundRefs.TurretTargetDetectorsRef != null
                ? GameRefs.GroundRefs.TurretTargetDetectorsRef(selectedTurret)
                : null;
            if (detectors != null && GameRefs.GroundRefs.DetectorScannerRef != null)
            {
                for (int i = 0; i < detectors.Count; i++)
                {
                    if (detectors[i] == null) continue;
                    Transform scannerTf = GameRefs.GroundRefs.DetectorScannerRef(detectors[i]);
                    if (scannerTf != null) return scannerTf;
                }
            }

            Transform elevTf = GetTurretElevationTransform(selectedTurret);
            if (elevTf != null) return elevTf;
            return selectedTurret.transform;
        }

        TargetDetector unitDetector = unit.GetComponentInChildren<TargetDetector>(true);
        if (unitDetector != null && GameRefs.GroundRefs.DetectorScannerRef != null)
        {
            Transform detScanner = GameRefs.GroundRefs.DetectorScannerRef(unitDetector);
            if (detScanner != null) return detScanner;
        }

        return unit.transform;
    }

    private static Radar GetCachedOnboardRadar(UnitCombatState st) =>
        st.OnboardRadar != null && st.Unit != null && st.OnboardRadar.transform.IsChildOf(st.Unit.transform)
            ? st.OnboardRadar
            : null;

    private static Turret GetSelectedTurret(UnitCombatState st)
    {
        if (st.SelectedGroupIndex >= 0 && st.SelectedGroupIndex < st.Groups.Count)
        {
            WeaponGroup g = st.Groups[st.SelectedGroupIndex];
            if (st.ActiveDisplayTurret != null)
            {
                for (int i = 0; i < g.StationIndices.Length; i++)
                {
                    if (st.TurretByStation.TryGetValue(g.StationIndices[i], out Turret t) && t == st.ActiveDisplayTurret)
                        return t;
                }
            }
            Turret fallback = null;
            for (int i = 0; i < g.StationIndices.Length; i++)
            {
                int stNum = g.StationIndices[i];
                if (st.TurretByStation.TryGetValue(stNum, out Turret t) && t != null)
                {
                    if (fallback == null) fallback = t;
                    bool blocked = st.BlockedStations.TryGetValue(stNum, out bool b) && b;
                    bool outOfArc = st.OutOfArcStations.TryGetValue(stNum, out bool o) && o;
                    if (!blocked && !outOfArc)
                        return t;
                }
            }
            if (fallback != null) return fallback;
        }
        return st.AllTurrets.Count > 0 ? st.AllTurrets[0] : null;
    }

    private static Transform GetTurretElevationTransform(Turret turret) =>
        turret != null && GameRefs.GroundRefs.TurretElevationTransformRef != null
            ? GameRefs.GroundRefs.TurretElevationTransformRef(turret)
            : null;

    // The game gives every bullet the firing unit's own velocity.
    private static Vec3 OwnVelocity(Unit unit)
    {
        Vector3 v = unit != null && unit.rb != null ? unit.rb.linearVelocity : Vector3.zero;
        return new Vec3(v.x, v.y, v.z);
    }

    // For the gun ring: where a shell fired now passes the aim point's distance. A barrel laid on target sits above the
    // aim point by the shell's drop, so its straight line would show the ring off a correct shot.
    private static bool TryShellPoint(UnitCombatState st, Unit unit, Turret turret, Vector3 boreDir, out Vector3 point)
    {
        point = default;
        if (!st.HasLastSolution || !st.HasLastAimWorldPoint || st.SelectedGroupIndex < 0 || st.SelectedGroupIndex >= st.Groups.Count)
            return false;
        WeaponGroup group = st.Groups[st.SelectedGroupIndex];
        WeaponStation station = FindStation(unit, group.StationIndices[0]);
        WeaponInfo info = station != null ? station.WeaponInfo : null;
        if (info == null || !(info.gun || group.Category == WeaponGroupCategory.Artillery) || info.muzzleVelocity <= 10f)
            return false;

        Vector3 muzzle = GetStationMuzzlePosition(unit, station, turret);
        Vec3 aim = st.LastSolution.LeadPoint;
        float flat = new Vector2(aim.X - muzzle.x, aim.Z - muzzle.z).magnitude;
        if (!BallisticSolver.TryPointAtDistance(new Vec3(muzzle.x, muzzle.y, muzzle.z), new Vec3(boreDir.x, boreDir.y, boreDir.z),
                info.muzzleVelocity, OwnVelocity(unit), flat, Scalar.Pull * MathF.Max(info.gravMult, 0f),
                MathF.Max(info.dragCoef, 0f), out Vec3 p))
            return false;
        point = new Vector3(p.X, p.Y, p.Z);
        return true;
    }

    private static Vector3 GetStationMuzzlePosition(Unit unit, WeaponStation ws, Turret turret)
    {
        if (TryGetStationMuzzleRay(unit, ws, turret, out Vector3 muzzlePos, out _, out bool exact) && exact)
            return muzzlePos;
        if (turret != null)
        {
            Transform elev = GetTurretElevationTransform(turret);
            if (elev != null) return elev.position;
            return turret.transform.position;
        }
        if (ws != null && ws.Weapons != null && ws.Weapons.Count > 0 && ws.Weapons[0] != null)
            return ws.Weapons[0].transform.position;
        return unit.transform.position;
    }

    private static WeaponStation FindStation(Unit unit, int stationNumber)
    {
        if (unit == null || unit.weaponStations == null) return null;
        for (int i = 0; i < unit.weaponStations.Count; i++)
        {
            WeaponStation ws = unit.weaponStations[i];
            if (ws != null && ws.Number == stationNumber)
                return ws;
        }
        return null;
    }

    private static bool IsStationReadyToFire(Unit unit, UnitCombatState st, int stationNumber)
    {
        WeaponStation ws = FindStation(unit, stationNumber);
        if (ws == null || ws.Ammo <= 0 || ws.Reloading) return false;
        if (!ws.Ready()) return false;
        if (st.BlockedStations.TryGetValue(stationNumber, out bool blocked) && blocked)
            return false;
        if (st.OutOfArcStations.TryGetValue(stationNumber, out bool outOfArc) && outOfArc)
            return false;
        return !(st.TurretByStation.TryGetValue(stationNumber, out Turret t) && IsStowed(unit, t));
    }

    // Only ground vehicles fold their turrets away. The Fathom's always reads as folded: her rig opens the hatch, not the game.
    private static bool IsStowed(Unit unit, Turret turret) =>
        turret != null && unit is GroundVehicle &&
        GameRefs.UnitControlRefs.TurretStowedRef != null &&
        GameRefs.UnitControlRefs.TurretStowedRef(turret);

    private static bool AnyStationReady(Unit unit, WeaponGroup g)
    {
        for (int i = 0; i < g.StationIndices.Length; i++)
        {
            WeaponStation ws = FindStation(unit, g.StationIndices[i]);
            if (ws != null && ws.Ammo > 0 && ws.Ready())
                return true;
        }
        return false;
    }

    private static int GetGroupAmmo(Unit unit, WeaponGroup g, out int maxAmmo, out bool anyReloading)
    {
        int total = 0;
        maxAmmo = 0;
        anyReloading = false;
        for (int i = 0; i < g.StationIndices.Length; i++)
        {
            WeaponStation ws = FindStation(unit, g.StationIndices[i]);
            if (ws == null) continue;
            total += System.Math.Max(0, ws.Ammo);
            maxAmmo += System.Math.Max(0, ws.FullAmmo);
            if (ws.Reloading) anyReloading = true;
        }
        return total;
    }

    private static float GetGroupReload01(Unit unit, WeaponGroup g, bool anyReloading)
    {
        float best = 0f, now = Time.timeSinceLevelLoad;
        for (int i = 0; i < g.StationIndices.Length; i++)
        {
            WeaponStation ws = FindStation(unit, g.StationIndices[i]);
            if (ws == null) continue;
            // A slow gun that fired is loading its next round for its fire interval, even with no magazine to refill.
            float interval = ws.WeaponInfo != null ? ws.WeaponInfo.fireInterval : 0f;
            float cycle = interval > 0.5f ? Mathf.Clamp01((now - ws.LastFiredTime) / interval) : 1f;
            float prog = Mathf.Min(cycle, anyReloading ? 1f - Mathf.Clamp01(ws.GetReloadStatusMin()) : 1f);
            if (prog > best) best = prog;
        }
        return best;
    }

    private static WeaponGroupCategory ClassifyWeapon(WeaponInfo info, bool onlyDefensive, bool firesWithoutAiming)
    {
        if (info.energy) return onlyDefensive ? WeaponGroupCategory.PointDefense : WeaponGroupCategory.Laser;
        if (onlyDefensive) return WeaponGroupCategory.PointDefense;
        if (info.missile || info.strategic) return WeaponGroupCategory.Missile;
        if (info.gun)
        {
            if (info.targetRequirements.maxRange >= 9000f && info.muzzleVelocity > 150f && info.fireInterval >= 1.5f)
                return WeaponGroupCategory.Artillery;
            if (info.fireInterval <= 0.35f)
                return WeaponGroupCategory.Autocannon;
            return WeaponGroupCategory.Cannon;
        }
        if (firesWithoutAiming) return WeaponGroupCategory.Rocket;
        return WeaponGroupCategory.Cannon;
    }

    private static bool RequiresRadarGuidance(WeaponInfo info, WeaponStation ws)
    {
        if (info == null || !info.missile) return false;
        // Only true radar-guided SAMs require a linked radar; optical/IR anti-surface missiles/drones (KRD-9, AGM-48) do not.
        bool isSam = info.effectiveness.antiAir >= 0.4f && info.effectiveness.antiAir > info.effectiveness.antiSurface;
        if (!isSam) return false;
        if (info.targetRequirements.maxRange >= 8000f)
            return true;
        return ws != null && ws.WeaponInfo != null && ws.WeaponInfo.overHorizon;
    }

    private static bool SupportsIndirectFire(WeaponInfo info, WeaponGroupCategory cat, bool isShip)
    {
        if (info == null) return false;
        if (cat == WeaponGroupCategory.Artillery || info.strategic || info.overHorizon)
            return true;
        if (cat == WeaponGroupCategory.Missile && info.targetRequirements.maxRange >= 5000f)
            return true;
        // Heavy long-range guns & ship-derived railguns (including land cruisers like Kolos) support Fire Control Map.
        if (info.gun && info.targetRequirements.maxRange >= 5000f && info.fireInterval >= 0.8f)
            return true;
        _ = isShip;
        return false;
    }
}
