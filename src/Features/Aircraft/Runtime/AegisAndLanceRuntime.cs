using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Cysharp.Threading.Tasks;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class AegisService : MonoBehaviour, ISceneService
{
    public void ResetForScene()
    {
        BoscaliSummer.Features.Airframes.Patches.AegisIndicatorPatch.ResetCache();
        VanguardRegistry.Clear();
        VanguardFlight.HawcxGlowing.Clear();
        VanguardFlight.ResetHamilcar();
        DroneOrders.Clear();
        DroneRoster.Clear();
        AegisTrigger.Clear();
        AlexService.Reset();
        ThreatScan.Clear();
    }
}

/// <summary>
/// An AEGIS interceptor pod listed among the aircraft's countermeasures: opens the cell doors, launches one dart at a
/// missile, counts ammo for the HUD and refills at rearm.
/// </summary>
internal sealed class AegisCountermeasure : Countermeasure, ICountermeasureCapacity
{
    private readonly List<MountedMissile> cells = new List<MountedMissile>();
    private Hardpoint mount;
    private bool rearmPending;

    public int MaxAmmo { get; private set; }
    public int PodIndex { get; internal set; }

    internal static bool HasNativeRail => GameRefs.AircraftRefs.MountedMissileFired?.FieldType == typeof(bool) &&
        GameRefs.AircraftRefs.MountedMissileRailDirection?.FieldType == typeof(MountedMissile.RailDirection) &&
        GameRefs.AircraftRefs.MountedMissileRailVector?.FieldType == typeof(Vector3) &&
        GameRefs.AircraftRefs.MountedMissileRemoveFromHardpoint != null &&
        GameRefs.AircraftRefs.MountedMissileRailLaunch?.ReturnType == typeof(UniTask);

    internal void AddCell(MountedMissile cell, Aircraft carrier, Hardpoint hardpoint)
    {
        if (cell == null) return;
        if (!cells.Contains(cell)) cells.Add(cell);
        if (aircraft != null || carrier == null) return;

        mount = hardpoint;
        if (mount.part != null) mount.part.OnDetach += OnHardpointDetached;
        displayName = AegisIntercept.DisplayName;
        displayImage = cell.info != null ? cell.info.weaponIcon : null;
        ammo = MaxAmmo = GetComponentsInChildren<MountedMissile>(true).Length;
        AegisDoors.AttachPod(transform);
        AegisDoors.ShowAmmo(transform, ammo);
        AegisTrigger.RegisterPod(carrier, this);
        AttachToUnit(carrier);
    }

    public override void Fire() => AegisTrigger.Fire(aircraft);

    public override void UpdateHUD()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && aircraft != null && hud.aircraft == aircraft &&
            AircraftReadout.ActiveCountermeasure(aircraft) is AegisCountermeasure)
            hud.DisplayCountermeasures(displayName, displayImage, AegisTrigger.TotalAmmo(aircraft));
    }

    public override void Rearm(Aircraft carrier, Unit rearmer)
    {
        rearmPending = false;
        bool rearmed = false;
        foreach (MountedMissile cell in cells)
        {
            if (cell == null || cell.ammo > 0 || !cell.IsAttached()) continue;

            if (cell.gameObject.activeSelf)
            {
                rearmPending = true;
                continue;
            }
            cell.Rearm(1, null);
            rearmed = true;
        }
        RecountAmmo();
        if (rearmed && rearmer != null && GameManager.IsLocalAircraft(carrier) && SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText("AEGIS rearmed by " + rearmer.unitName, 5f);
    }

    private void RecountAmmo()
    {
        ammo = 0;
        foreach (MountedMissile cell in cells)
            if (cell != null) ammo += cell.ammo;
        AegisDoors.ShowAmmo(transform, ammo);
    }

    internal int ReadyCell()
    {
        for (int i = 0; i < cells.Count; i++)
        {
            MountedMissile cell = cells[i];
            if (cell != null && cell.ammo > 0 && cell.IsAttached()) return i;
        }
        return -1;
    }

    internal bool LaunchCell(int cellIndex, Missile threat)
    {
        if (cellIndex < 0 || cellIndex >= cells.Count) return false;
        MountedMissile cell = cells[cellIndex];
        if (cell == null || cell.ammo <= 0 || !cell.IsAttached()) return false;

        cell.railVector = cell.railDirection switch
        {
            MountedMissile.RailDirection.Forward => Vector3.forward,
            MountedMissile.RailDirection.Backward => Vector3.back,
            MountedMissile.RailDirection.Up => Vector3.up,
            MountedMissile.RailDirection.Left => Vector3.left,
            MountedMissile.RailDirection.Right => Vector3.right,
            _ => Vector3.down,
        };
        Spend(cell);
        if (mount.bayDoors != null) mount.SpringOpenBayDoors();
        AegisDoors.Open(cell);
        Release(cell, threat).Forget();
        return true;
    }

    private void Spend(MountedMissile cell)
    {
        cell.RemoveFromHardpoint();
        cell.fired = true;
        cell.ammo = 0;
        RecountAmmo();
    }

    private async UniTask Release(MountedMissile cell, Missile threat)
    {
        await cell.RailLaunch(aircraft, threat);
        if (this != null && aircraft != null && rearmPending)
        {
            Rearm(aircraft, null);
            RefreshSelectedHud();
        }
    }

    internal void RefreshSelectedHud()
    {
        if (aircraft != null && GameManager.IsLocalAircraft(aircraft) &&
            AircraftReadout.ActiveCountermeasure(aircraft) is AegisCountermeasure)
            aircraft.countermeasureManager.UpdateHUD();
    }

    private void OnHardpointDetached(UnitPart part) => Destroy(this);

    public override void OnDestroy()
    {
        if (mount?.part != null) mount.part.OnDetach -= OnHardpointDetached;
        if (aircraft != null) AegisTrigger.UnregisterPod(aircraft, this);
        base.OnDestroy();
    }
}

/// <summary>
/// Picks which missile an AEGIS pod shoots at and from which pod and cell when the countermeasure key is held; decided on
/// the host, with client pods only copying the launch.
/// </summary>
internal static class AegisTrigger
{
    private sealed class DeployState
    {
        public readonly List<AegisCountermeasure> Pods = new List<AegisCountermeasure>();
        public int LastFrame = -1;
        public float LastSeen = -1f;
        public AegisCountermeasure LastPod;
        public float NextFire, NextScan;
        public float NextNotice;
    }

    private static readonly Dictionary<Aircraft, DeployState> States = new Dictionary<Aircraft, DeployState>();
    private static readonly List<Aircraft> DeadAircraft = new List<Aircraft>();
    private static readonly List<Missile> CandidateMissiles = new List<Missile>();
    private static AegisThreat[] candidateBuf = new AegisThreat[32];

    public static bool IsAegis(WeaponInfo info) =>
        info != null && info.name.StartsWith(VanguardKeys.AegisInfo, StringComparison.Ordinal);

    public static void Clear()
    {
        States.Clear();
        CandidateMissiles.Clear();
    }

    internal static void RegisterPod(Aircraft aircraft, AegisCountermeasure pod)
    {
        if (aircraft == null || pod == null) return;
        PruneDead();
        if (!States.TryGetValue(aircraft, out DeployState state))
            States[aircraft] = state = new DeployState();
        pod.PodIndex = state.Pods.Count;
        state.Pods.Add(pod);
    }

    internal static void UnregisterPod(Aircraft aircraft, AegisCountermeasure pod)
    {
        if (aircraft == null || !States.TryGetValue(aircraft, out DeployState state)) return;
        state.Pods.Remove(pod);
        for (int i = 0; i < state.Pods.Count; i++)
            if (state.Pods[i] != null) state.Pods[i].PodIndex = i;
        if (state.Pods.Count == 0) States.Remove(aircraft);
    }

    internal static bool HasPods(Aircraft aircraft) =>
        aircraft != null && States.ContainsKey(aircraft);

    internal static int TotalAmmo(Aircraft aircraft)
    {
        if (aircraft == null || !States.TryGetValue(aircraft, out DeployState state)) return 0;
        int sum = 0;
        foreach (AegisCountermeasure pod in state.Pods)
            if (pod != null) sum += pod.ammo;
        return sum;
    }

    internal static void MirrorLaunch(Aircraft aircraft, byte podIndex, byte cellIndex, byte reportedAmmo)
    {
        if (aircraft == null || aircraft.IsServer || !States.TryGetValue(aircraft, out DeployState state) ||
            podIndex >= state.Pods.Count) return;
        AegisCountermeasure pod = state.Pods[podIndex];
        if (pod == null || !pod.LaunchCell(cellIndex, null)) return;
        pod.ammo = Mathf.Clamp(reportedAmmo, 0, pod.MaxAmmo);
        AegisDoors.ShowAmmo(pod.transform, pod.ammo);
        pod.RefreshSelectedHud();
    }

    internal static void Fire(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || !aircraft.IsServer ||
            !States.TryGetValue(aircraft, out DeployState state) || Time.frameCount == state.LastFrame) return;
        float now = Time.timeSinceLevelLoad;
        bool held = AegisIntercept.IsHeld(now, state.LastSeen);
        state.LastFrame = Time.frameCount;
        state.LastSeen = now;
        if (now < state.NextFire || (held && now < state.NextScan)) return;

        AegisCountermeasure pod = null;
        int cellIndex = -1;
        int after = state.Pods.IndexOf(state.LastPod) + 1;
        for (int i = 0; i < state.Pods.Count; i++)
        {
            AegisCountermeasure candidate = state.Pods[(after + i) % state.Pods.Count];
            if (candidate != null && (cellIndex = candidate.ReadyCell()) >= 0)
            {
                pod = candidate;
                break;
            }
        }
        if (pod == null)
        {
            Notice(aircraft, state, AegisCue.Empty, now, held);
            return;
        }

        Missile threat = FindClosestThreat(aircraft, allowEngagedFallback: !held);
        if (threat == null)
        {
            state.NextScan = now + 0.1f;
            Notice(aircraft, state, AegisCue.NoThreat, now, held);
            return;
        }

        if (!pod.LaunchCell(cellIndex, threat)) return;
        state.LastPod = pod;
        state.NextFire = now + AegisIntercept.FireCooldown;
        pod.RefreshSelectedHud();
        float range = FastMath.Distance(threat.GlobalPosition(), aircraft.GlobalPosition());
        AegisNet.RaiseLaunch(aircraft, (byte)pod.PodIndex, (byte)cellIndex, (byte)Mathf.Clamp(pod.ammo, 0, byte.MaxValue), range);
    }

    private static void Notice(Aircraft aircraft, DeployState state, AegisCue cue, float now, bool held)
    {
        if (held || now < state.NextNotice) return;
        state.NextNotice = now + AegisIntercept.NoticeCooldown;
        AegisNet.Raise(aircraft, cue);
    }

    private static Missile FindClosestThreat(Aircraft aircraft, bool allowEngagedFallback)
    {
        CandidateMissiles.Clear();
        GlobalPosition hostPos = aircraft.GlobalPosition();
        Vector3 hostVel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        List<Unit> units = UnitRegistry.allUnits;
        int count = 0;

        for (int i = 0; i < units.Count; i++)
        {
            if (!(units[i] is Missile m) || m == null || m.disabled || m.owner == aircraft) continue;
            if (m.definition != null && VanguardKeys.RoleOf(m.definition.jsonKey) == VanguardRole.Interceptor) continue;

            if (count >= candidateBuf.Length) Array.Resize(ref candidateBuf, candidateBuf.Length * 2);
            Vector3 mVel = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
            candidateBuf[count] = new AegisThreat
            {
                RelativePosition = m.GlobalPosition() - hostPos,
                RelativeVelocity = mVel - hostVel,
                MissileVelocity = mVel,
                TrackingHost = m.targetID == aircraft.persistentID,
                EnemyFaction = m.NetworkHQ != aircraft.NetworkHQ,
                AlreadyEngaged = VanguardRegistry.IsAegisTargeting(aircraft, m),
            };
            CandidateMissiles.Add(m);
            count++;
        }

        int pick = AegisIntercept.PickClosest(candidateBuf, count, allowEngagedFallback);
        return pick >= 0 ? CandidateMissiles[pick] : null;
    }

    private static void PruneDead()
    {
        foreach (Aircraft a in States.Keys)
            if (a == null) DeadAircraft.Add(a);
        foreach (Aircraft a in DeadAircraft) States.Remove(a);
        DeadAircraft.Clear();
    }
}

/// <summary>
/// The part of the Vanguard missile brain that flies an AEGIS interceptor on the host: tipping it over after launch,
/// leading the target and killing a missile or hitting an aircraft on contact.
/// </summary>
internal sealed partial class VanguardFlight
{
    private bool snap;

    private void InitAegis()
    {
        snap = target is Aircraft;
        if (!missile.IsServer) return;
        if (snap && !SnapInEnvelope())
        {
            snap = false;
        }
        if (snap)
        {
            return;
        }
        Vector3 up = launcher != null ? launcher.transform.up : Vector3.up;
        Vector3 reference = launcher != null ? launcher.transform.forward : Vector3.forward;
        missile.rb.rotation = Quaternion.LookRotation(up, reference);
        missile.rb.angularVelocity = Vector3.zero;
    }

    private float AegisLifetime() => snap ? AegisSnap.Lifetime : AegisIntercept.DefenceLifetime;

    private bool SnapInEnvelope()
    {
        if (launcher == null || target == null) return false;
        Vector3 to = target.GlobalPosition() - launcher.GlobalPosition();
        return AegisSnap.ServerAccepts(to.magnitude, Vector3.Angle(launcher.transform.forward, to));
    }

    private void PlanIntercept(GlobalPosition pos)
    {
        if (target == null || target.disabled)
        {
            Detonate();
            return;
        }
        GlobalPosition tPos = target.GlobalPosition();
        Vector3 tVel = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
        Vector3 rel = tPos - pos;
        float closing = Mathf.Max(100f, -Vector3.Dot(tVel - missile.rb.linearVelocity, rel.normalized));
        float tgo = Mathf.Clamp(rel.magnitude / closing, 0f, 4f);
        missile.SetAimpoint(tPos + tVel * tgo, tVel);
    }

    private void SlewDuringDrop()
    {
        if (target == null || target.disabled) return;
        Rigidbody rb = missile.rb;
        Vector3 tVel = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
        Vector3 to = target.GlobalPosition() + tVel * 0.5f - missile.GlobalPosition();
        if (to.sqrMagnitude < 1f) return;
        Quaternion want = Quaternion.LookRotation(to.normalized, Vector3.up);
        rb.angularVelocity = Vector3.zero;
        rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, want, DropSlewDegPerSec * Time.fixedDeltaTime));
    }

    private void CheckIntercept()
    {
        if (target == null || target.disabled) return;
        Vector3 relative = target.GlobalPosition() - missile.GlobalPosition();
        if (missile.IsServer && missile.timeSinceSpawn >= AegisEnvelope.ArmSeconds && hasInterceptSample)
        {
            Vector3 closing = (target.rb != null ? target.rb.linearVelocity : Vector3.zero) - missile.rb.linearVelocity;
            if (target is Missile threat && AegisEnvelope.Contact(previousInterceptRelative, relative, AegisEnvelope.ProximityRadius))
            {
                float damage = Mathf.Max(AegisSnap.Damage(missile.pierceDamage, closing.magnitude, 1f), AegisIntercept.MinKillDamage);
                threat.TakeDamage(damage, 0f, 1f, 0f, 0f, Dealer());
                AegisNet.Raise(launcher, AegisCue.Destroyed);
                Detonate();
                return;
            }
            if (snap && AegisSnap.Contact(previousInterceptRelative, relative, closing, Time.fixedDeltaTime,
                    AegisSnap.ContactRadius(target.maxRadius)))
            {
                SnapHit(closing.magnitude);
                return;
            }
        }
        previousInterceptRelative = relative;
        hasInterceptSample = true;
    }

    private void SnapHit(float closing)
    {
        UnitPart struck = null;
        float best = float.MaxValue;
        Vector3 at = missile.transform.position;
        foreach (UnitPart part in target.partLookup)
        {
            if (part == null || part.IsDetached()) continue;
            float d = (part.transform.position - at).sqrMagnitude;
            if (d < best)
            {
                best = d;
                struck = part;
            }
        }
        if (struck != null) struck.TakeDamage(AegisSnap.Damage(missile.pierceDamage, closing, AegisSnap.DamageScale), 0f, 1f, 0f, 0f, Dealer());
        AegisNet.Raise(launcher, AegisCue.SnapHit);
        Detonate();
    }

    private PersistentID Dealer() => launcher != null ? launcher.persistentID : missile.persistentID;
}

internal enum LancePhase : byte { Idle, Charging, Cycling, Recharging, Fault }

internal struct LanceLook
{
    public float Charge, Heat, SinceShot, LastPower, Recharge01;
    public bool Charging, Fault;
}

/// <summary>
/// State of one LANCE railgun pod: charge, rail heat, recharge and last shot, on the machine flying the aircraft, or
/// estimated from received shots for everyone else.
/// </summary>
internal sealed class LancePod
{
    public readonly Gun Gun;
    public readonly Aircraft Aircraft;
    public WeaponStation Station;
    public LancePodView View;
    public LancePhase Phase;
    public float HoldStart, LastHold, Heat, CycleEnd, ReadyAt, RechargeTotal, LastPower, NextSend, NextEmpty;
    public float ShotAt = -99f;
    public int LastAmmo = -1;

    public float RemoteCharge, RemoteAt = -99f, FxPower, FxAt = -99f;

    public LancePod(Gun gun, Aircraft aircraft)
    {
        Gun = gun;
        Aircraft = aircraft;
    }

    public bool Owner => Aircraft != null && Aircraft.LocalSim;

    public int Rank => Phase == LancePhase.Charging ? 3 : Phase != LancePhase.Idle ? 2 : Heat > 0.12f ? 1 : 0;

    public float Draw(float now)
    {
        LanceLook look = Look(now);
        return look.Charging ? LanceDraw.ChargeDraw(look.Charge)
            : look.Recharge01 >= 0f ? LanceDraw.RechargeDraw(LastPower, look.Recharge01) : 0f;
    }

    public void Mirror(LancePod lead)
    {
        Phase = lead.Phase;
        HoldStart = lead.HoldStart;
        LastHold = lead.LastHold;
        Heat = lead.Heat;
        CycleEnd = lead.CycleEnd;
        ReadyAt = lead.ReadyAt;
        RechargeTotal = lead.RechargeTotal;
        LastPower = lead.LastPower;
        ShotAt = lead.ShotAt;
        LastAmmo = lead.LastAmmo;
    }

    public WeaponStation ResolveStation()
    {
        List<WeaponStation> stations = Aircraft != null ? Aircraft.weaponStations : null;
        if (stations == null || Gun == null) return Station = null;
        if (Station != null && Station.Number < stations.Count && stations[Station.Number] == Station &&
            Station.Weapons != null && Station.Weapons.Contains(Gun)) return Station;
        // A rearm can rebuild the stations without replacing the aircraft.
        foreach (WeaponStation station in stations)
            if (station != null && station.Weapons != null && station.Weapons.Contains(Gun))
                return Station = station;
        return Station = null;
    }

    public LanceLook Look(float now)
    {
        var look = new LanceLook { Heat = Heat, SinceShot = ShotAt > 0f ? now - ShotAt : -1f, LastPower = LastPower, Recharge01 = -1f };
        if (Owner)
        {
            if (Phase == LancePhase.Charging)
            {
                look.Charging = true;
                look.Charge = LanceCapacitor.Charge(now - HoldStart);
            }
            else if (Phase != LancePhase.Idle && RechargeTotal > 0f)
                look.Recharge01 = Mathf.Clamp01(1f - (ReadyAt - now) / RechargeTotal);
            look.Fault = Phase == LancePhase.Fault;
            return look;
        }
        float age = now - RemoteAt;
        if (age < 0.6f && RemoteCharge > 0f)
        {
            look.Charging = true;
            look.Charge = Mathf.Min(1f, RemoteCharge + 0.4f * Mathf.Min(age, 0.5f));
        }
        else if (look.SinceShot >= 0f)
        {
            float refill = look.SinceShot / (LanceCapacitor.CyclingSeconds + LanceCapacitor.RechargeSeconds(LastPower));
            look.Recharge01 = refill < 1f ? refill : -1f;
        }
        return look;
    }
}

/// <summary>
/// Runs the LANCE railgun for the machine flying the aircraft: hold fire to charge, release to shoot, then recoil, rail
/// heat, recharge, faults and the HUD lines.
/// </summary>
internal sealed class LanceService : MonoBehaviour, ISceneService
{
    private const string Owner = "vanguard.lance";
    private const string Channel = "lance";

    public static readonly Dictionary<Gun, LancePod> Pods = new Dictionary<Gun, LancePod>();
    private static readonly List<LancePod> Scratch = new List<LancePod>(4), Volley = new List<LancePod>(4);
    private static readonly string[] DeratedWords = new string[102], SagWords = new string[102], CoolWords = new string[400];

    public static bool AutoRelease = true;
    private static LanceService instance;

    private readonly List<Gun> gone = new List<Gun>();
    private HudLineHandle chargeLine, heatLine, busLine;

    private void Awake() => instance = this;

    private static readonly Dictionary<WeaponInfo, bool> LanceInfos = new Dictionary<WeaponInfo, bool>();

    public static bool IsLance(Gun gun)
    {
        if (gun == null) return false;
        if (Pods.ContainsKey(gun)) return true;
        WeaponInfo info = gun.info;
        if (info == null) return false;
        if (!LanceInfos.TryGetValue(info, out bool lance)) LanceInfos[info] = lance = info.name.Contains(VanguardKeys.LanceInfo);
        return lance;
    }

    public void ResetForScene()
    {
        LanceInfos.Clear();
        Pods.Clear();
        gone.Clear();
        ReleaseLines();
        LanceServer.Reset();
    }

    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    public static LancePod Register(Gun gun, Aircraft aircraft)
    {
        if (Pods.TryGetValue(gun, out LancePod pod)) return pod;
        pod = new LancePod(gun, aircraft);
        Pods[gun] = pod;
        if (!GameManager.IsHeadless) pod.View = LancePodView.Attach(pod);
        return pod;
    }

    public static List<LancePod> PodsIn(Aircraft aircraft, byte stationNumber)
    {
        Scratch.Clear();
        if (aircraft != null && stationNumber < aircraft.weaponStations.Count)
            foreach (Weapon weapon in aircraft.weaponStations[stationNumber].Weapons)
                if (weapon is Gun gun && Pods.TryGetValue(gun, out LancePod pod)) Scratch.Add(pod);
        return Scratch;
    }

    public static int AttachedIn(WeaponStation station)
    {
        int attached = 0;
        foreach (Weapon weapon in station.Weapons)
            if (weapon is Gun gun && gun.IsAttached() && Pods.ContainsKey(gun)) attached++;
        return attached;
    }

    internal static LancePod LeadOf(WeaponStation station)
    {
        if (station == null) return null;
        foreach (Weapon weapon in station.Weapons)
            if (weapon is Gun gun && gun.IsAttached() && !gun.Safety && gun.bulletsLoaded > 0 && Pods.TryGetValue(gun, out LancePod pod)) return pod;
        return null;
    }

    private static LancePod CycleOwner(WeaponStation station)
    {
        LancePod lead = LeadOf(station);
        if (lead != null || station == null) return lead;
        foreach (Weapon weapon in station.Weapons)
            if (weapon is Gun gun && Pods.TryGetValue(gun, out LancePod pod)) return pod;
        return null;
    }

    public static void Notice(HudTone tone, string text, string detail = null)
    {
        if (instance != null && HudBus.Bound) HudBus.Notice(Channel, tone, text, detail);
    }

    internal static bool TryState(Aircraft me, out int rounds, out float value, out bool charging, out bool recharging)
    {
        rounds = 0;
        value = 1f;
        charging = recharging = false;
        if (me == null || me.disabled || me.weaponStations == null || Pods.Count == 0) return false;
        LancePod best = null;
        WeaponStation selected = me.weaponManager != null ? me.weaponManager.currentWeaponStation : null;
        foreach (LancePod pod in Pods.Values)
        {
            if (pod.Gun == null || pod.Aircraft != me || !pod.Gun.IsAttached()) continue;
            if (Prefer(pod, best, selected)) best = pod;
        }
        if (best == null) return false;
        // The ammo and charge must refer to the same attached pod, even after a loadout change.
        rounds = best.Station.Ammo;
        LanceLook look = best.Look(Time.time);
        charging = look.Charging;
        recharging = look.Recharge01 >= 0f;
        value = charging ? look.Charge : recharging ? look.Recharge01 : 1f;
        return true;
    }

    private static bool Prefer(LancePod pod, LancePod current, WeaponStation selected)
    {
        if (pod.ResolveStation() == null) return false;
        if (current == null) return true;
        if (selected != null)
        {
            bool selectedPod = pod.Station == selected;
            if (selectedPod != (current.Station == selected)) return selectedPod;
        }
        return pod.Rank > current.Rank;
    }

    public static void Hold(Gun gun, WeaponStation station)
    {
        if (gun == null || station == null) return;
        if (!Pods.TryGetValue(gun, out LancePod pod)) pod = Register(gun, gun.attachedUnit as Aircraft);
        Aircraft aircraft = pod.Aircraft;
        if (aircraft == null || !aircraft.LocalSim || gun.Safety || !gun.IsAttached()) return;
        pod.Station = station;
        gun.SetWeaponStation(station);

        if (aircraft.weaponManager.currentWeaponStation != station) return;
        float now = Time.time;
        LancePod lead = LeadOf(station);
        if (lead != null && lead != pod) return;
        if (pod.Phase == LancePhase.Charging)
        {
            pod.LastHold = now;
            return;
        }
        if (pod.Phase != LancePhase.Idle) return;
        if (gun.bulletsLoaded <= 0 || station.Ammo <= 0)
        {
            if (aircraft.Player != null && now >= pod.NextEmpty)
            {
                pod.NextEmpty = now + 2f;
                Notice(HudTone.Warning, "LANCE EMPTY");
            }
            return;
        }
        pod.Phase = LancePhase.Charging;
        pod.HoldStart = pod.LastHold = pod.NextSend = now;
    }

    private void Update()
    {
        float now = Time.time, dt = Time.deltaTime;
        gone.Clear();
        GameManager.GetLocalAircraft(out Aircraft me);
        WeaponStation selected = me != null && me.weaponManager != null ? me.weaponManager.currentWeaponStation : null;
        LancePod mine = null;
        foreach (KeyValuePair<Gun, LancePod> pair in Pods)
        {
            LancePod pod = pair.Value;
            if (pod.Gun == null || pod.Aircraft == null)
            {
                gone.Add(pair.Key);
                continue;
            }
            if (pod.Aircraft.disabled) continue;
            pod.Heat = LanceHeat.Step(pod.Heat, pod.Aircraft.speed, dt);
            if (pod.Owner)
            {
                LancePod owner = CycleOwner(pod.ResolveStation());
                if (owner == null || owner == pod) Tick(pod, now);
                else pod.Mirror(owner);
            }
            if (pod.Aircraft == me && pod.Gun.IsAttached() && Prefer(pod, mine, selected)) mine = pod;
        }
        for (int i = 0; i < gone.Count; i++) Pods.Remove(gone[i]);
        LanceServer.Prune(now);
        Hud(mine, now);
    }

    private static void Tick(LancePod pod, float now)
    {
        Aircraft aircraft = pod.Aircraft;
        WeaponStation station = pod.ResolveStation();
        if (station == null) return;
        if (pod.LastAmmo >= 0 && station.Ammo > pod.LastAmmo)
        {
            pod.Heat = 0f;
            if (pod.Phase != LancePhase.Charging) pod.Phase = LancePhase.Idle;
        }
        pod.LastAmmo = station.Ammo;
        switch (pod.Phase)
        {
            case LancePhase.Charging:
                if (!CanHold(pod))
                {
                    pod.Phase = LancePhase.Idle;
                    LanceNet.SendCancel(pod);
                    break;
                }
                float charge = LanceCapacitor.Charge(now - pod.HoldStart);
                bool held = now - pod.LastHold <= LanceCapacitor.ReleaseGap;
                if (!held || (aircraft.Player == null && AutoRelease && charge >= LanceCapacitor.AiReleaseCharge)) Release(pod, now);
                else if (now >= pod.NextSend)
                {
                    pod.NextSend = now + 0.25f;
                    LanceNet.SendCharge(pod, charge);
                }
                break;
            case LancePhase.Cycling:
                if (now >= pod.CycleEnd) pod.Phase = LancePhase.Recharging;
                break;
            case LancePhase.Recharging:
            case LancePhase.Fault:
                if (now >= pod.ReadyAt)
                {
                    pod.Phase = LancePhase.Idle;
                    if (station == aircraft.weaponManager.currentWeaponStation && station.Ammo > 0 && GameManager.IsLocalAircraft(aircraft))
                        Notice(HudTone.Info, "LANCE READY", "HOLD FIRE TO CHARGE");
                }
                break;
        }
    }

    private static bool CanHold(LancePod pod) =>
        pod.Gun != null && pod.Station != null && pod.Aircraft.weaponManager.currentWeaponStation == pod.Station &&
        !pod.Station.SafetyIsOn(pod.Aircraft) && pod.Gun.IsAttached() && !pod.Gun.Safety &&
        pod.Station.Ammo > 0 && pod.Gun.bulletsLoaded > 0;

    private static void Release(LancePod pod, float now)
    {
        WeaponStation station = pod.Station;
        Aircraft aircraft = pod.Aircraft;
        Volley.Clear();
        foreach (Weapon weapon in station.Weapons)
            if (weapon is Gun g && g.IsAttached() && !g.Safety && g.bulletsLoaded > 0 && Pods.TryGetValue(g, out LancePod member) &&
                AircraftParts.InTheWay(g) == null) Volley.Add(member);
        int count = Volley.Count;
        if (count == 0)
        {
            pod.Phase = LancePhase.Idle;
            return;
        }
        float requested = LanceCapacitor.Power01(LanceCapacitor.Charge(pod.LastHold - pod.HoldStart));
        bool fault = LanceHeat.IsFault(pod.Heat);
        float power = requested * (fault ? LanceHeat.FaultPower : LanceHeat.Derate(pod.Heat));

        if (GameAccess.IsServer())
        {
            LanceServer.Enqueue(aircraft, power, now, count);
            LanceNet.ServerShot(pod, power);
        }
        else LanceNet.SendRelease(pod, requested, count);
        int ammoBefore = station.Ammo;
        for (int i = 0; i < count; i++)
        {
            Gun gun = Volley[i].Gun;
            station.Ammo = ammoBefore - i;
            gun.tracerSize = LanceCapacitor.Tracer(power);
            gun.SpawnBullet(0f);
            gun.bulletsLoaded--;
            gun.ammo--;
        }
        station.Ammo = ammoBefore;
        station.UpdateLastFired(count);
        station.Updated();

        pod.Heat += LanceHeat.ShotHeat(power);
        float recharge = LanceCapacitor.CyclingSeconds + (fault
            ? Mathf.Max(LanceCapacitor.RechargeSeconds(power), LanceHeat.FaultLockout)
            : LanceCapacitor.RechargeSeconds(power));
        pod.Phase = fault ? LancePhase.Fault : LancePhase.Cycling;
        pod.CycleEnd = now + LanceCapacitor.CyclingSeconds;
        pod.ReadyAt = now + recharge;
        pod.RechargeTotal = recharge;
        pod.LastPower = power;
        pod.ShotAt = now;

        Kick(aircraft, pod.Gun, power);
        foreach (LancePod member in Volley)
            if (member.View != null) member.View.PlayShot(power);
        if (aircraft.Player != null)
        {
            if (fault) Notice(HudTone.Warning, "RAIL FAULT. COOLING");
            if (GameManager.GetLocalAircraft(out Aircraft me) && me == aircraft)
            {
                LanceCapacitor.Shake(power, out float low, out float high);
                if (SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.ShakeCamera(low, high);
            }
        }
    }

    private static void Kick(Aircraft aircraft, Gun gun, float power)
    {
        Rigidbody rb = aircraft.rb;
        if (rb == null) return;
        LanceCapacitor.Kick(power, out float back, out float noseUp);
        rb.AddForce(-gun.transform.forward * back, ForceMode.VelocityChange);
        rb.AddTorque(-aircraft.transform.right * noseUp, ForceMode.VelocityChange);
    }

    private void Hud(LancePod pod, float now)
    {
        if (!HudBus.Bound) return;
        VanguardHudFeeds.DeclareChannel(Channel, "LANCE");
        if (pod == null || !pod.Owner || pod.Aircraft.Player == null || pod.Aircraft.disabled)
        {
            ReleaseLines();
            return;
        }
        LanceLook look = pod.Look(now);
        WeaponStation station = pod.ResolveStation();
        bool selected = station != null && pod.Aircraft.weaponManager.currentWeaponStation == station;

        if (look.Charging)
        {
            chargeLine ??= VanguardHudFeeds.Acquire( Owner, Channel, "charge");
            if (look.Charge >= 0.995f) chargeLine?.Set(HudTone.Info, "LANCE READY", "RELEASE TO FIRE", 1f);
            else chargeLine?.Set(HudTone.Caution, "LANCE CHARGE", TierWord(LanceCapacitor.TierOf(look.Charge)), look.Charge);
        }
        else if (pod.Phase == LancePhase.Fault)
        {
            chargeLine ??= VanguardHudFeeds.Acquire( Owner, Channel, "charge");
            chargeLine?.Set(HudTone.Warning, "RAIL FAULT", CoolingWord(pod.ReadyAt - now), Mathf.Max(0f, look.Recharge01));
        }
        else if (pod.Phase == LancePhase.Cycling)
        {
            chargeLine ??= VanguardHudFeeds.Acquire( Owner, Channel, "charge");
            chargeLine?.Set(HudTone.Caution, "LANCE CYCLING", "RAIL RESET", Mathf.Max(0f, look.Recharge01));
        }
        else if (pod.Phase == LancePhase.Recharging)
        {
            chargeLine ??= VanguardHudFeeds.Acquire( Owner, Channel, "charge");
            chargeLine?.Set(HudTone.Caution, "LANCE RECHARGE", "BANK PRIMING", Mathf.Max(0f, look.Recharge01));
        }
        else if (selected)
        {
            chargeLine ??= VanguardHudFeeds.Acquire( Owner, Channel, "charge");
            bool safe = station.SafetyIsOn(pod.Aircraft);
            if (station.Ammo <= 0 || (!safe && LeadOf(station) == null))
                chargeLine?.Set(HudTone.Caution, "LANCE EMPTY", "REARM REQUIRED", 0f);
            else if (safe)
                chargeLine?.Set(HudTone.Info, "LANCE SAFE", "ARM TO CHARGE", 0f);
            else chargeLine?.Set(HudTone.Info, "LANCE STANDBY", "HOLD FIRE · RELEASE TO SHOOT", 0f);
        }
        else
        {
            chargeLine?.Release();
            chargeLine = null;
        }

        if (pod.Heat >= 0.12f || look.Charging)
        {
            heatLine ??= VanguardHudFeeds.Acquire( Owner, Channel, "heat");
            HudTone tone = pod.Heat >= LanceHeat.DerateStart ? HudTone.Warning : pod.Heat >= LanceHeat.HotAt ? HudTone.Caution : HudTone.Info;
            heatLine?.Set(tone, "RAIL HEAT", HeatWord(pod.Heat), Mathf.Min(pod.Heat, 1f));
        }
        else
        {
            heatLine?.Release();
            heatLine = null;
        }

        float sag = LanceEngineDraw.SagOf(pod.Aircraft);
        float draw = pod.Draw(now);
        if (draw >= 0.05f)
        {
            busLine ??= VanguardHudFeeds.Acquire( Owner, Channel, "bus");
            int sagPct = Mathf.RoundToInt(sag * 100f);
            busLine?.Set(HudTone.Caution, "BUS DRAW", sagPct > 0 ? Cached(SagWords, sagPct, "AB OFFLINE  -", "% THRUST") : "BUS STANDBY", draw);
        }
        else
        {
            busLine?.Release();
            busLine = null;
        }

        if (look.Charging)
        {
            float level = LanceDraw.FlickerLevel(look.Charge);
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null && level > 0f) hud.jamAccumulation = Mathf.Max(hud.jamAccumulation, 0.35f * level);
            if (level > 0.5f && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.ShakeCamera(0.03f * level, 0.06f * level);
        }
    }

    private static string TierWord(LanceTier tier) =>
        tier == LanceTier.Snap ? "SNAP SHOT" : tier == LanceTier.Punch ? "PUNCH SHOT" : "THROUGH-SHOT";

    private static string HeatWord(float heat)
    {
        switch (LanceHeat.BandOf(heat))
        {
            case HeatBand.Cool: return "NOMINAL";
            case HeatBand.Warm: return "WARM";
            case HeatBand.Hot: return "HOT";
            case HeatBand.Derated: return Cached(DeratedWords, Mathf.RoundToInt((1f - LanceHeat.Derate(heat)) * 100f), "DERATED -", "% POWER");
            default: return "OVERHEAT  NEXT SHOT FAULTS";
        }
    }

    private static string Cached(string[] cache, int index, string prefix, string suffix)
    {
        index = Mathf.Clamp(index, 0, cache.Length - 1);
        return cache[index] ??= prefix + index + suffix;
    }

    private static string CoolingWord(float seconds)
    {
        int tenths = Mathf.Clamp(Mathf.CeilToInt(seconds * 10f), 0, CoolWords.Length - 1);
        return CoolWords[tenths] ??= "COOLING  " + tenths / 10 + "." + tenths % 10;
    }

    private void ReleaseLines()
    {
        chargeLine?.Release();
        heatLine?.Release();
        busLine?.Release();
        chargeLine = heatLine = busLine = null;
    }
}

/// <summary>
/// The host's side of the LANCE railgun: accepts or refuses a client's shot, matches hits to charge power, and drives the
/// slug through several units in line with falling damage.
/// </summary>
internal static class LanceServer
{
    private sealed class Shooter
    {
        public readonly LancePending Queue = new LancePending();
        public readonly Dictionary<byte, LanceRail> Rails = new Dictionary<byte, LanceRail>(2);

        public LanceRail Rail(byte station)
        {
            if (!Rails.TryGetValue(station, out LanceRail rail)) Rails[station] = rail = new LanceRail();
            return rail;
        }
    }

    private static readonly Dictionary<uint, Shooter> Shooters = new Dictionary<uint, Shooter>();
    private static readonly Dictionary<Unit, int> Crossed = new Dictionary<Unit, int>();
    private static readonly List<uint> Dead = new List<uint>();
    private static readonly RaycastHit[] Buffer = new RaycastHit[128];
    private static readonly IComparer<RaycastHit> ByDistance = Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));
    private static float nextPrune;

    public static int LastUnits, LastParts, LastFriendly;
    public static float LastReach, LastSpan, LastFirstUnit, LastLastUnit;

    public static void Reset()
    {
        Shooters.Clear();
        Crossed.Clear();
        nextPrune = 0f;
        LastUnits = LastParts = LastFriendly = 0;
        LastReach = LastSpan = LastFirstUnit = LastLastUnit = 0f;
    }

    private static Shooter Of(Aircraft aircraft)
    {
        uint id = aircraft.persistentID.Id;
        if (!Shooters.TryGetValue(id, out Shooter shooter)) Shooters[id] = shooter = new Shooter();
        return shooter;
    }

    public static float HeatOf(Aircraft aircraft, byte station) =>
        Shooters.TryGetValue(aircraft.persistentID.Id, out Shooter s) && s.Rails.TryGetValue(station, out LanceRail rail) ? rail.Heat : 0f;

    public static void Prune(float now)
    {
        if (now < nextPrune) return;
        nextPrune = now + 2f;
        Dead.Clear();
        foreach (uint id in Shooters.Keys)
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) || unit == null || unit.disabled) Dead.Add(id);
        foreach (uint id in Dead) Shooters.Remove(id);
    }

    public static void Enqueue(Aircraft aircraft, float power, float now, int count = 1)
    {
        LancePending queue = Of(aircraft).Queue;
        for (int i = 0; i < count; i++) queue.Add(power, now);
    }

    public static bool Release(Aircraft aircraft, byte station, int ammo, float requested01, int count, float now, out float power, out float heat)
    {
        Shooter s = Of(aircraft);
        LanceRail rail = s.Rail(station);
        bool accepted = rail.TryRelease(requested01, now, aircraft.speed, ammo, out power);
        heat = rail.Heat;
        if (!accepted)
        {
            return false;
        }
        Enqueue(aircraft, power, now, Math.Max(1, count));
        return true;
    }

    public static void Resolve(Vector3 position, Vector3 velocity, PersistentID dealer)
    {
        UnitRegistry.TryGetUnit(dealer, out Unit shooter);
        float power = LanceCapacitor.UnmatchedPower;
        LanceClaim claim = LanceClaim.Unmatched;
        if (shooter != null && Shooters.TryGetValue(shooter.persistentID.Id, out Shooter s)) claim = s.Queue.Claim(Time.time, out power);
        if (claim == LanceClaim.Duplicate)
        {
            return;
        }
        try
        {
            Penetrate(position, velocity, power, shooter, dealer);
        }
        catch (Exception e)
        {
            Plugin.Logger?.LogError("LANCE through-shot failed: " + e);
        }
    }

    private static int Cast(Vector3 origin, Vector3 dir, float distance) =>
        Physics.RaycastNonAlloc(origin, dir, Buffer, distance, ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.MusicAreaMask), QueryTriggerInteraction.Ignore);

    public static void Penetrate(Vector3 position, Vector3 velocity, float power, Unit shooter, PersistentID dealer)
    {
        if (!GameAccess.IsServer())
        {
            return;
        }

        float speed = Mathf.Min(velocity.magnitude, LanceCapacitor.MuzzleVelocity);
        if (speed < 1f) return;
        Vector3 dir = velocity.normalized;
        float reach = LanceSlug.ThroughReach(power);
        DamageEffects.BlastFrag(LanceCapacitor.Blast(power), position, dealer, PersistentID.None);

        Vector3 origin = position - dir * 0.3f;
        float castDistance = reach + 0.4f;
        int count = Cast(origin, dir, castDistance);

        for (int tries = 0; count >= Buffer.Length && tries < 4; tries++)
        {
            castDistance *= 0.5f;
            count = Cast(origin, dir, castDistance);
        }
        reach = Mathf.Min(reach, castDistance - 0.4f);
        Array.Sort(Buffer, 0, count, ByDistance);
        Crossed.Clear();
        int parts = 0, friendly = 0;
        Vector3 end = position;
        float firstUnit = 0f, lastUnit = 0f;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = Buffer[i];
            PhysicsMaterial material = hit.collider.sharedMaterial;
            if (material == GameAssets.i.terrainMaterial || material == GameAssets.i.WaterMaterial || hit.point.y < Datum.LocalSeaY)
            {
                end = hit.point;
                break;
            }
            if (!hit.collider.gameObject.TryGetComponent<IDamageable>(out var damageable)) continue;
            Unit unit = damageable.GetUnit();
            if (unit != null && unit == shooter) continue;
            int index;
            bool entered = false;
            if (unit == null) index = Math.Max(0, Crossed.Count - 1);
            else if (!Crossed.TryGetValue(unit, out index))
            {
                if (Crossed.Count > 0 && shooter != null && unit.NetworkHQ != null && unit.NetworkHQ == shooter.NetworkHQ)
                {
                    friendly++;
                    continue;
                }
                if (Crossed.Count >= LanceSlug.MaxUnits) break;
                index = Crossed.Count;
                Crossed[unit] = index;
                entered = true;
            }
            if (++parts > LanceSlug.MaxParts) break;
            float damage = LanceSlug.HitPierce(power, speed, Vector3.Dot(dir, -hit.normal), index);
            damageable.TakeDamage(damage, 1f, 0f, 0f, 0f, dealer);
            if (parts == 1) firstUnit = damage;
            if (entered) lastUnit = damage;
            end = hit.point;
            speed = LanceSlug.Residual(speed, damage, damageable.GetArmorProperties().pierceArmor);
            if (!LanceSlug.Continues(speed)) break;
        }
        LastUnits = Crossed.Count;
        LastParts = parts;
        LastFriendly = friendly;
        LastReach = reach;
        LastSpan = Vector3.Distance(position, end);
        LastFirstUnit = firstUnit;
        LastLastUnit = lastUnit;
        if (Crossed.Count >= 2 || LanceSlug.ThroughEnabled(power)) LanceNet.ServerBeam(dealer, position, end, Crossed.Count);
    }
}

/// <summary>
/// Takes thrust from an aircraft's engines while its LANCE railgun charges or recharges, so the jet loses power; restores
/// the engines' own loss values afterwards.
/// </summary>
[DefaultExecutionOrder(1000)]
internal sealed class LanceEngineDraw : MonoBehaviour, ISceneService
{
    private struct Mark
    {
        public float Written, Base;
    }

    private static readonly Dictionary<object, Mark> Marks = new Dictionary<object, Mark>();
    private static readonly Dictionary<TurbineEngine, float> Throttle = new Dictionary<TurbineEngine, float>();
    private static readonly Dictionary<Aircraft, float> Sags = new Dictionary<Aircraft, float>();

    private readonly Dictionary<Aircraft, float> draw = new Dictionary<Aircraft, float>();
    private readonly List<Aircraft> ended = new List<Aircraft>();

    public static bool HasActive => Throttle.Count > 0;

    public static float ThrottleFactor(TurbineEngine engine) => Throttle.TryGetValue(engine, out float factor) ? factor : 1f;

    public static float SagOf(Aircraft aircraft) => aircraft != null && Sags.TryGetValue(aircraft, out float sag) ? sag : 0f;

    public void ResetForScene()
    {
        Marks.Clear();
        Throttle.Clear();
        Sags.Clear();
        draw.Clear();
    }

    private void OnDestroy() => ResetForScene();

    private void FixedUpdate()
    {
        if (LanceService.Pods.Count == 0 && Sags.Count == 0) return;
        float now = Time.time;
        draw.Clear();
        foreach (LancePod pod in LanceService.Pods.Values)
        {
            if (pod.Gun == null || pod.Aircraft == null || pod.Aircraft.disabled || !pod.Owner) continue;
            float level = pod.Draw(now);
            if (!draw.TryGetValue(pod.Aircraft, out float best) || level > best) draw[pod.Aircraft] = level;
        }
        foreach (KeyValuePair<Aircraft, float> pair in draw)
        {
            Aircraft aircraft = pair.Key;
            float sag = LanceDraw.Sag(pair.Value, LanceDraw.EnergyGate(aircraft.speed, aircraft.radarAlt), aircraft.Player == null);
            if (sag > 0f || Sags.ContainsKey(aircraft)) Apply(aircraft, sag);
        }
        ended.Clear();
        foreach (Aircraft aircraft in Sags.Keys)
            if (aircraft == null || aircraft.disabled || !draw.ContainsKey(aircraft)) ended.Add(aircraft);
        foreach (Aircraft aircraft in ended)
        {
            if (aircraft != null) Apply(aircraft, 0f);
            Sags.Remove(aircraft);
        }
    }

    private static void Apply(Aircraft aircraft, float sag)
    {
        if (sag > 0f) Sags[aircraft] = sag;
        else Sags.Remove(aircraft);
        foreach (IEngine engine in aircraft.engineStates)
        {
            if (engine is Turbofan fan)
            {
                float dry = fan.staticThrust * fan.dynamicThrustFactorSmoothed;
                Overlay(fan, ref fan.parasiticThrustLoss, LanceDraw.JetLossNewtons(dry, sag));
            }
            else if (engine is Turbojet jet)
            {
                Overlay(jet, ref jet.parasiticThrustLoss, LanceDraw.JetLossNewtons(jet.maxThrust, sag));
            }
            else if (engine is TurbineEngine prop)
            {
                if (sag > 0f) Throttle[prop] = LanceDraw.TurbineThrottleFactor(sag);
                else Throttle.Remove(prop);
            }
        }
    }

    private static void Overlay(object engine, ref float loss, float extra)
    {
        float baseLoss = Marks.TryGetValue(engine, out Mark mark) && loss == mark.Written ? mark.Base : loss;
        loss = baseLoss + extra;
        if (extra > 0f) Marks[engine] = new Mark { Written = loss, Base = baseLoss };
        else Marks.Remove(engine);
    }
}
