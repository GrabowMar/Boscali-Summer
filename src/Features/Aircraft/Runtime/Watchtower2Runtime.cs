using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the ASQ-30B Watchtower II targeting pod from the stock jamming pod, with its name, icon, mass and price, and
/// recognises the weapon station that carries it.
/// </summary>
internal static class Watchtower2Store
{
    private static readonly string[] Carriers = { "SpecialFlarePod", "ECMPod1", "ARM1_single", "JammingPod1" };
    private static Sprite cachedIcon;
    private static bool iconLookedUp;

    internal static void Reset()
    {
        cachedIcon = null;
        iconLookedUp = false;
    }

    public static void Register(ModuleContext context)
    {
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.WatchtowerMount,
            Donor = "JammingPod1",
            Carriers = Carriers,
            Build = Build,
            AiPicks = false,
        });
        context.AddSceneService<Watchtower2Service>(60);
    }

    internal static bool IsWatchtowerStation(WeaponStation station)
    {
        if (station == null) return false;
        if (station.WeaponInfo != null && station.WeaponInfo.name == VanguardKeys.WatchtowerInfo) return true;
        if (station.Weapons != null)
        {
            for (int i = 0; i < station.Weapons.Count; i++)
                if (station.Weapons[i] is Watchtower2Unit) return true;
        }
        return false;
    }

    internal static void ApplyLabel(WeaponInfo target)
    {
        if (target == null || target.name != VanguardKeys.WatchtowerInfo) return;
        target.weaponName = WatchtowerDomain.Name;
        target.shortName = WatchtowerDomain.ShortName;
        target.description = WatchtowerDomain.Description;
        Sprite icon = GetIcon();
        if (icon != null) target.weaponIcon = icon;
    }

    private static void Build(WeaponMount mount)
    {
        GameObject root = mount.prefab;
        RuntimeStores.DestroyComponents<Weapon>(root);
        RuntimeStores.DestroyComponents<Countermeasure>(root);
        StoreArt.Replace(root.transform, StoreArt.Watchtower);

        WeaponInfo info = mount.info != null ? UnityEngine.Object.Instantiate(mount.info) : ScriptableObject.CreateInstance<WeaponInfo>();
        info.name = VanguardKeys.WatchtowerInfo;
        info.weaponPrefab = null;
        info.weaponName = WatchtowerDomain.Name;
        info.shortName = WatchtowerDomain.ShortName;
        info.description = WatchtowerDomain.Description;
        info.effectiveness = default;
        info.targetRequirements = new TargetRequirements { maxRange = WatchtowerDomain.FacRangeM };
        info.pK = 0f;
        info.fireInterval = WatchtowerDomain.FacThrottleS;
        info.muzzleVelocity = 0f;
        info.maxSpeed = 0f;
        info.pierceDamage = 0f;
        info.blastDamage = 0f;
        info.visibilityWhenFired = 0f;
        info.costPerRound = 0f;
        info.massPerRound = 0f;
        info.missile = info.bomb = info.glideBomb = info.boresight = info.laserGuided = info.overHorizon = info.nuclear = info.strategic = false;
        info.gun = info.cargo = info.troops = info.sling = info.useWeaponDoors = false;
        Sprite icon = GetIcon();
        if (icon != null) info.weaponIcon = icon;

        Watchtower2Unit unit = root.AddComponent<Watchtower2Unit>();
        unit.info = info;
        unit.ammo = 1;
        unit.Rearmable = false;
        root.AddComponent<Watchtower2Gimbal>();

        mount.info = info;
        mount.mountName = WatchtowerDomain.Name;
        mount.ammo = 1;
        mount.emptyMass = WatchtowerDomain.MassKg;
        mount.mass = WatchtowerDomain.MassKg;
        mount.emptyCost = WatchtowerDomain.Cost;
        mount.countermeasure = mount.radar = mount.turret = false;
    }

    private static Sprite GetIcon()
    {
        if (iconLookedUp) return cachedIcon;
        iconLookedUp = true;
        cachedIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Watchtower_Icon.png", 100f, 1024 * 1024);
        return cachedIcon;
    }
}

internal sealed class Watchtower2Unit : DetachedPartPod
{
    private bool registered;

    public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
    {
        Unfit();
        base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
        ammo = 1;
        if (aircraft != null)
        {
            WatchtowerPod.Add(aircraft);
            Watchtower2Service.AddPod(aircraft, this);
            registered = true;
        }
    }

    public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)
    {
        ammo = 1;
        if (carrier == null || carrier.disabled || !IsAttached()) return;
        if (!carrier.LocalSim) return;
        if (!Watchtower2Service.TryAcceptLocalToggle(carrier)) return;
        WatchtowerNet.RequestToggle(carrier, WatchtowerNet.ModeToggle);
    }

    public override int GetAmmoLoaded() => 1;

    public override int GetAmmoTotal() => 1;

    public override int GetFullAmmo() => 1;

    private void OnDisable() => Unfit();

    protected override void OnPodDetached() => Unfit();

    protected override void OnDestroy()
    {
        base.OnDestroy();
        Unfit();
    }

    private void Unfit()
    {
        DetachListener();
        if (registered)
        {
            registered = false;
            WatchtowerPod.Remove(carrier);
            Watchtower2Service.RemovePod(carrier, this);
        }
        carrier = null;
    }
}

/// <summary>
/// Runs fitted Watchtower II pods: extra laser channels, FAC auto-paint of ground targets, and infrared and radar emission
/// spotting on the host, plus the pilot's HUD line.
/// </summary>
internal sealed class Watchtower2Service : MonoBehaviour, ISceneService
{
    private const string Channel = "vg.watchtower";

    private sealed class AircraftState
    {
        public Aircraft Aircraft;
        public FactionHQ BoundHq;
        public readonly List<Watchtower2Unit> Pods = new List<Watchtower2Unit>(2);
        public readonly HashSet<Unit> OwnedLased = new HashSet<Unit>();
        public readonly List<uint> PublishedLasedIds = new List<uint>(WatchtowerDomain.MaxChannels);
        public LaserDesignator BoundDesignator;
        public int OriginalMaxTargets;
        public float OriginalRange;
        public bool AppliedBoost;
        public bool FacAutoPaint;
        public float LastLocalToggleAt = -10f;
        public int ChannelCap = WatchtowerDomain.FirstPodBonusChannels;
    }

    private sealed class ClientMirror
    {
        public bool FacActive;
        public int ChannelCap;
        public int LasedCount;
        public readonly List<uint> Targets = new List<uint>(WatchtowerDomain.FacMaxTargets);
    }

    private static readonly Dictionary<Aircraft, AircraftState> States = new Dictionary<Aircraft, AircraftState>();
    private static readonly Dictionary<uint, ClientMirror> Mirrors = new Dictionary<uint, ClientMirror>();
    private static readonly List<Aircraft> DeadKeys = new List<Aircraft>(8);
    private static readonly List<Unit> ReleaseScratch = new List<Unit>(16);
    private static readonly List<Unit> DesiredScratch = new List<Unit>(16);
    private static readonly List<Unit> GridScratch = new List<Unit>(64);
    private static readonly List<WatchtowerFacCandidate> FacCandidates = new List<WatchtowerFacCandidate>(64);
    private static readonly List<uint> SelectedIds = new List<uint>(WatchtowerDomain.FacMaxTargets);
    private static readonly HashSet<(FactionHQ, PersistentID)> Reported = new HashSet<(FactionHQ, PersistentID)>();

    private float nextMaws, nextFac, nextIrst, nextEsm;
    private HudLineHandle hudLine;

    public static bool HasPod(Aircraft aircraft) =>
        aircraft != null && !aircraft.disabled && States.TryGetValue(aircraft, out AircraftState state) && state.Pods.Count > 0;

    public static int PodCount(Aircraft aircraft) =>
        aircraft != null && !aircraft.disabled && States.TryGetValue(aircraft, out AircraftState state) ? state.Pods.Count : 0;

    internal static bool TryAcceptLocalToggle(Aircraft aircraft)
    {
        if (aircraft == null || !States.TryGetValue(aircraft, out AircraftState state)) return false;
        float now = Time.unscaledTime;
        if (now - state.LastLocalToggleAt < WatchtowerDomain.FacThrottleS) return false;
        state.LastLocalToggleAt = now;
        return true;
    }

    internal static void AddPod(Aircraft aircraft, Watchtower2Unit pod)
    {
        if (aircraft == null || pod == null) return;
        if (!States.TryGetValue(aircraft, out AircraftState state))
        {
            state = new AircraftState { Aircraft = aircraft };
            States[aircraft] = state;
        }
        if (!state.Pods.Contains(pod)) state.Pods.Add(pod);
        ApplyDesignatorBoost(state);
    }

    internal static void RemovePod(Aircraft aircraft, Watchtower2Unit pod)
    {
        if (ReferenceEquals(aircraft, null) || !States.TryGetValue(aircraft, out AircraftState state)) return;
        state.Pods.Remove(pod);
        if (state.Pods.Count > 0 && aircraft != null && !aircraft.disabled)
        {
            ApplyDesignatorBoost(state);
            return;
        }
        ReleaseAllOwnedLased(state);
        RestoreDesignator(state);
        if (aircraft != null && GameAccess.IsServer())
            WatchtowerNet.BroadcastState(aircraft, false, 0, Array.Empty<uint>());
        States.Remove(aircraft);
    }

    internal static void SetFacServer(Aircraft aircraft, byte mode)
    {
        if (!GameAccess.IsServer() || aircraft == null || aircraft.disabled) return;
        if (!States.TryGetValue(aircraft, out AircraftState state) || state.Pods.Count == 0) return;
        bool next = mode == WatchtowerNet.ModeOn || (mode == WatchtowerNet.ModeToggle && !state.FacAutoPaint);
        if (state.FacAutoPaint == next) return;
        state.FacAutoPaint = next;
        RefreshLaserChannels(state, forceBroadcast: true);
        if (GameManager.GetLocalAircraft(out Aircraft me) && me == aircraft && HudBus.Bound)
        {
            VanguardHudFeeds.DeclareChannel(Channel, "WATCHTOWER");
            HudBus.Notice(Channel, next ? HudTone.Info : HudTone.Caution,
                next ? "FAC AUTO-PAINT ON" : "FAC AUTO-PAINT OFF",
                next ? "70° CONE · 20 KM · MAX 4" : "MANUAL DESIGNATION");
        }
    }

    internal static void ApplyClientState(WatchtowerFacState msg)
    {
        if (!Mirrors.TryGetValue(msg.AircraftId, out ClientMirror mirror))
        {
            mirror = new ClientMirror();
            Mirrors[msg.AircraftId] = mirror;
        }
        bool changed = mirror.FacActive != msg.FacActive;
        mirror.FacActive = msg.FacActive;
        mirror.ChannelCap = msg.ChannelCap;
        mirror.LasedCount = msg.LasedCount;
        mirror.Targets.Clear();
        if (msg.Target0 != 0u) mirror.Targets.Add(msg.Target0);
        if (msg.Target1 != 0u) mirror.Targets.Add(msg.Target1);
        if (msg.Target2 != 0u) mirror.Targets.Add(msg.Target2);
        if (msg.Target3 != 0u) mirror.Targets.Add(msg.Target3);

        if (changed && GameManager.GetLocalAircraft(out Aircraft me) && me != null && me.persistentID.Id == msg.AircraftId && HudBus.Bound)
        {
            VanguardHudFeeds.DeclareChannel(Channel, "WATCHTOWER");
            HudBus.Notice(Channel, msg.FacActive ? HudTone.Info : HudTone.Caution,
                msg.FacActive ? "FAC AUTO-PAINT ON" : "FAC AUTO-PAINT OFF",
                msg.FacActive ? "70° CONE · 20 KM · MAX 4" : "MANUAL DESIGNATION");
        }
    }

    internal static void SendSnapshots(INetworkPlayer peer)
    {
        foreach (AircraftState state in States.Values)
        {
            if (state.Aircraft == null || state.Aircraft.disabled || state.Pods.Count == 0) continue;
            WatchtowerNet.SendSnapshotTo(peer, state.Aircraft.persistentID.Id, state.FacAutoPaint, state.ChannelCap, state.PublishedLasedIds);
        }
    }

    internal static bool TryGetAimTargets(Aircraft aircraft, out Vector3 primaryWorld, out Vector3 auxWorld, out bool hasAux)
    {
        primaryWorld = default;
        auxWorld = default;
        hasAux = false;
        if (aircraft == null || aircraft.disabled) return false;

        if (States.TryGetValue(aircraft, out AircraftState state))
        {
            int found = 0;
            foreach (Unit u in state.OwnedLased)
            {
                if (u == null || u.disabled) continue;
                if (found == 0) primaryWorld = u.transform.position;
                else { auxWorld = u.transform.position; hasAux = true; return true; }
                found++;
            }
            if (found > 0) return true;
        }

        if (Mirrors.TryGetValue(aircraft.persistentID.Id, out ClientMirror mirror) && mirror.Targets.Count > 0)
        {
            int found = 0;
            for (int i = 0; i < mirror.Targets.Count; i++)
            {
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = mirror.Targets[i] }, out Unit u) || u == null || u.disabled) continue;
                if (found == 0) primaryWorld = u.transform.position;
                else { auxWorld = u.transform.position; hasAux = true; return true; }
                found++;
            }
            if (found > 0) return true;
        }

        List<Unit> list = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
        if (list != null && list.Count > 0)
        {
            int found = 0;
            for (int i = 0; i < list.Count; i++)
            {
                Unit u = list[i];
                if (u == null || u.disabled) continue;
                if (found == 0) primaryWorld = u.transform.position;
                else { auxWorld = u.transform.position; hasAux = true; return true; }
                found++;
            }
            if (found > 0) return true;
        }
        return false;
    }

    internal static void ClearAllStatic()
    {
        foreach (AircraftState state in States.Values)
        {
            ReleaseAllOwnedLased(state);
            RestoreDesignator(state);
        }
        States.Clear();
        Mirrors.Clear();
        SensorLases.Reset();
        DeadKeys.Clear();
        ReleaseScratch.Clear();
        DesiredScratch.Clear();
        GridScratch.Clear();
        FacCandidates.Clear();
        SelectedIds.Clear();
        Reported.Clear();
        WatchtowerPod.Reset();
        WatchtowerNet.Reset();
    }

    public void ResetForScene()
    {
        ClearAllStatic();
        nextMaws = nextFac = nextIrst = nextEsm = 0f;
        hudLine?.Release();
        hudLine = null;
    }

    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (!MissionProfile.AllowsModule("vanguard"))
        {
            if (hudLine != null) UpdateHud(null, false);
            return;
        }
        float now = Time.time;
        if (now < nextMaws && now < nextFac && now < nextIrst && now < nextEsm) return;
        try
        {
            if (now >= nextMaws)
            {
                nextMaws = now + 0.5f;
                PruneDead();
                GameManager.GetLocalAircraft(out Aircraft me);
                bool warning = WatchtowerPod.SetWarning(me);
                UpdateHud(HasPod(me) ? me : null, warning);
            }
            bool doFac = now >= nextFac;
            bool doIrst = now >= nextIrst;
            bool doEsm = now >= nextEsm;
            if (doFac) nextFac = now + WatchtowerDomain.FacRefreshPeriodS;
            if (doIrst) nextIrst = now + WatchtowerDomain.IrstPeriodS;
            if (doEsm) nextEsm = now + WatchtowerDomain.EsmPeriodS;

            if ((!doFac && !doIrst && !doEsm) || !GameAccess.IsServer() || States.Count == 0) return;
            Reported.Clear();
            foreach (AircraftState state in States.Values)
            {
                Aircraft ac = state.Aircraft;
                if (ac == null || ac.disabled || ac.NetworkHQ == null || state.Pods.Count == 0) continue;
                if (doFac)
                {
                    ApplyDesignatorBoost(state);
                    RefreshLaserChannels(state, forceBroadcast: false);
                }
                if (doIrst) RunIrst(ac);
                if (doEsm) RunEsm(ac);
            }
        }
        catch (Exception ex) { PatchGuard.Report("Vanguard.Watchtower2", ex); }
    }

    private void UpdateHud(Aircraft me, bool mawsBoosted)
    {
        if (me == null || !HudBus.Bound)
        {
            hudLine?.Release();
            hudLine = null;
            return;
        }
        bool fac = false;
        int activeLased = 0;
        int cap = WatchtowerDomain.FirstPodBonusChannels;
        if (GameAccess.IsServer() && States.TryGetValue(me, out AircraftState state))
        {
            fac = state.FacAutoPaint;
            cap = state.ChannelCap;
            activeLased = CountActiveLased(state);
        }
        else if (Mirrors.TryGetValue(me.persistentID.Id, out ClientMirror mirror))
        {
            fac = mirror.FacActive;
            cap = mirror.ChannelCap > 0 ? mirror.ChannelCap : WatchtowerDomain.TotalLaserChannels(1, PodCount(me));
            activeLased = mirror.LasedCount;
        }
        else
        {
            cap = WatchtowerDomain.TotalLaserChannels(1, PodCount(me));
            LaserDesignator ld = me.GetLaserDesignator();
            if (ld != null) activeLased = ld.LasedTargetCount();
        }
        VanguardHudFeeds.DeclareChannel(Channel, "WATCHTOWER");
        hudLine ??= VanguardHudFeeds.Acquire("vanguard.watchtower2", Channel, "status");
        string detail = mawsBoosted ? "RELAY ×2.5 · 180°" : "RELAY ×2.5 · IRST";
        hudLine?.Set(fac ? HudTone.Caution : HudTone.Info, WatchtowerDomain.HudSummary(fac, activeLased, cap), detail,
            cap > 0 ? Mathf.Clamp01((float)activeLased / cap) : 0f);
    }

    private static int CountActiveLased(AircraftState state)
    {
        int count = state.OwnedLased.Count;
        LaserDesignator ld = state.Aircraft != null ? state.Aircraft.GetLaserDesignator() : null;
        if (ld != null)
        {
            List<Unit> nativeList = ld.GetLasedTargets();
            if (nativeList != null)
            {
                for (int i = 0; i < nativeList.Count; i++)
                {
                    Unit u = nativeList[i];
                    if (u != null && !u.disabled && !state.OwnedLased.Contains(u)) count++;
                }
            }
        }
        return Mathf.Min(count, state.ChannelCap);
    }

    private static void PruneDead()
    {
        DeadKeys.Clear();
        foreach (KeyValuePair<Aircraft, AircraftState> pair in States)
        {
            Aircraft ac = pair.Key;
            AircraftState state = pair.Value;
            for (int i = state.Pods.Count - 1; i >= 0; i--)
                if (state.Pods[i] == null || !state.Pods[i].IsAttached()) state.Pods.RemoveAt(i);
            if (ac == null || ac.disabled || state.Pods.Count == 0) DeadKeys.Add(ac);
        }
        for (int i = 0; i < DeadKeys.Count; i++)
        {
            Aircraft dead = DeadKeys[i];
            if (States.TryGetValue(dead, out AircraftState state))
            {
                ReleaseAllOwnedLased(state);
                RestoreDesignator(state);
                States.Remove(dead);
            }
        }
        DeadKeys.Clear();
    }

    private static void ApplyDesignatorBoost(AircraftState state)
    {
        Aircraft ac = state.Aircraft;
        if (ac == null || ac.disabled) return;
        LaserDesignator ld = ac.GetLaserDesignator();
        if (ld == null)
        {
            state.BoundDesignator = null;
            state.AppliedBoost = false;
            state.ChannelCap = WatchtowerDomain.TotalLaserChannels(0, state.Pods.Count);
            return;
        }
        if (state.BoundDesignator != ld)
        {
            RestoreDesignator(state);
            state.BoundDesignator = ld;
            state.OriginalMaxTargets = GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef != null
                ? GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef(ld)
                : ld.GetMaxTargets();
            state.OriginalRange = GameRefs.AircraftRefs.LaserDesignatorRangeRef != null
                ? GameRefs.AircraftRefs.LaserDesignatorRangeRef(ld)
                : 15000f;
            state.AppliedBoost = true;
        }
        int boostedMax = WatchtowerDomain.TotalLaserChannels(state.OriginalMaxTargets, state.Pods.Count);
        float boostedRange = WatchtowerDomain.LaserRange(state.OriginalRange, state.Pods.Count);
        state.ChannelCap = boostedMax;
        if (GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef != null)
            GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef(ld) = boostedMax;
        if (GameRefs.AircraftRefs.LaserDesignatorRangeRef != null)
            GameRefs.AircraftRefs.LaserDesignatorRangeRef(ld) = boostedRange;
    }

    private static void RestoreDesignator(AircraftState state)
    {
        if (!state.AppliedBoost || state.BoundDesignator == null) return;
        if (GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef != null)
            GameRefs.AircraftRefs.LaserDesignatorMaxTargetsRef(state.BoundDesignator) = state.OriginalMaxTargets;
        if (GameRefs.AircraftRefs.LaserDesignatorRangeRef != null)
            GameRefs.AircraftRefs.LaserDesignatorRangeRef(state.BoundDesignator) = state.OriginalRange;
        state.AppliedBoost = false;
        state.BoundDesignator = null;
    }

    private static void RefreshLaserChannels(AircraftState state, bool forceBroadcast)
    {
        Aircraft ac = state.Aircraft;
        FactionHQ hq = ac != null ? ac.NetworkHQ : null;
        if (ac == null || ac.disabled || hq == null)
        {
            ReleaseAllOwnedLased(state);
            return;
        }
        if (state.BoundHq != hq)
        {
            ReleaseAllOwnedLased(state);
            state.BoundHq = hq;
        }

        DesiredScratch.Clear();
        LaserDesignator nativeLd = ac.GetLaserDesignator();
        Vector3 origin = ac.transform.position;
        GlobalPosition globalOrigin = ac.GlobalPosition();
        int cap = state.ChannelCap;

        // 1. If the aircraft has NO native LaserDesignator, Watchtower II directly designates player-selected targets up to cap at 22 km.
        if (nativeLd == null && ac.weaponManager != null)
        {
            List<Unit> selected = ac.weaponManager.GetTargetList();
            if (selected != null)
            {
                for (int i = 0; i < selected.Count && DesiredScratch.Count < cap; i++)
                {
                    Unit u = selected[i];
                    if (u == null || u.disabled || u.NetworkHQ == hq) continue;
                    if (!FastMath.InRange(u.GlobalPosition(), globalOrigin, WatchtowerDomain.LaserRangeM)) continue;
                    if (!u.LineOfSight(origin, 1000f)) continue;
                    if (!DesiredScratch.Contains(u)) DesiredScratch.Add(u);
                }
            }
        }

        // 2. If FAC AUTO-PAINT is enabled, auto-paint up to 4 priority hostile surface/SAM threats in the 70° lower-hemisphere cone (20 km).
        if (state.FacAutoPaint)
        {
            int nativeUsed = nativeLd != null ? nativeLd.LasedTargetCount() : 0;
            int room = Mathf.Min(WatchtowerDomain.FacMaxTargets, Mathf.Max(0, cap - nativeUsed - DesiredScratch.Count));
            if (room > 0)
            {
                FacCandidates.Clear();
                BattlefieldGrid.GetUnitsInRangeNonAlloc(globalOrigin, WatchtowerDomain.FacRangeM, GridScratch);
                Vector3 forward = ac.transform.forward;
                Vector3 down = -ac.transform.up;
                for (int i = 0; i < GridScratch.Count; i++)
                {
                    Unit u = GridScratch[i];
                    if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                    if (u is Missile || u is Aircraft) continue;
                    if (nativeLd != null && nativeLd.IsLased(u)) continue;
                    if (DesiredScratch.Contains(u)) continue;
                    Vector3 offset = u.transform.position - origin;
                    if (!WatchtowerDomain.InFacCone(forward, down, offset, WatchtowerDomain.FacRangeM)) continue;
                    if (!u.LineOfSight(origin, 1000f)) continue;
                    float dist = offset.magnitude;
                    float score = WatchtowerDomain.FacThreatScore(
                        u.HasRadarEmission(),
                        u is Ship,
                        u is GroundVehicle,
                        u is Building,
                        dist);
                    FacCandidates.Add(new WatchtowerFacCandidate(u.persistentID.Id, score));
                }
                WatchtowerDomain.SelectFacTargets(FacCandidates, SelectedIds, room);
                for (int i = 0; i < SelectedIds.Count; i++)
                {
                    if (UnitRegistry.TryGetUnit(new PersistentID { Id = SelectedIds[i] }, out Unit u) && u != null && !u.disabled)
                    {
                        DesiredScratch.Add(u);
                        Report(hq, u);
                    }
                }
            }
        }

        // Release any owned laser channel no longer in DesiredScratch (strict ref-count parity).
        bool changed = forceBroadcast;
        ReleaseScratch.Clear();
        foreach (Unit current in state.OwnedLased)
        {
            if (current == null || current.disabled || !DesiredScratch.Contains(current))
                ReleaseScratch.Add(current);
        }
        for (int i = 0; i < ReleaseScratch.Count; i++)
        {
            Unit gone = ReleaseScratch[i];
            state.OwnedLased.Remove(gone);
            if (gone != null) hq.UpdateLasedState(gone, false);
            changed = true;
        }

        // Acquire new owned laser channels.
        for (int i = 0; i < DesiredScratch.Count; i++)
        {
            Unit target = DesiredScratch[i];
            if (target == null || target.disabled) continue;
            if (state.OwnedLased.Add(target))
            {
                hq.UpdateLasedState(target, true);
                changed = true;
            }
        }

        if (changed)
        {
            state.PublishedLasedIds.Clear();
            foreach (Unit u in state.OwnedLased)
                if (u != null && !u.disabled) state.PublishedLasedIds.Add(u.persistentID.Id);
            if (nativeLd != null)
            {
                List<Unit> nativeTargets = nativeLd.GetLasedTargets();
                if (nativeTargets != null)
                {
                    for (int i = 0; i < nativeTargets.Count && state.PublishedLasedIds.Count < WatchtowerDomain.MaxChannels; i++)
                    {
                        Unit u = nativeTargets[i];
                        if (u != null && !u.disabled && !state.PublishedLasedIds.Contains(u.persistentID.Id))
                            state.PublishedLasedIds.Add(u.persistentID.Id);
                    }
                }
            }
            WatchtowerNet.BroadcastState(ac, state.FacAutoPaint, state.ChannelCap, state.PublishedLasedIds);
            SensorLases.Publish(ac.persistentID.Id, state.OwnedLased);
        }
    }

    private static void ReleaseAllOwnedLased(AircraftState state)
    {
        if (state.OwnedLased.Count == 0) return;
        FactionHQ hq = state.BoundHq != null ? state.BoundHq : (state.Aircraft != null ? state.Aircraft.NetworkHQ : null);
        if (hq != null)
        {
            foreach (Unit u in state.OwnedLased)
                if (u != null) hq.UpdateLasedState(u, false);
        }
        state.OwnedLased.Clear();
        state.PublishedLasedIds.Clear();
        if (!ReferenceEquals(state.Aircraft, null)) SensorLases.Publish(state.Aircraft.persistentID.Id, null);
    }

    private static void RunIrst(Aircraft aircraft)
    {
        Vector3 pos = aircraft.transform.position;
        Vector3 forward = aircraft.transform.forward;
        FactionHQ hq = aircraft.NetworkHQ;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(aircraft.GlobalPosition(), WatchtowerDomain.IrstRangeM, GridScratch);
        for (int i = 0; i < GridScratch.Count; i++)
        {
            Unit unit = GridScratch[i];
            if (unit is Aircraft && unit != null && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq &&
                WatchtowerDomain.InIrst(forward, unit.transform.position - pos, WatchtowerDomain.IrstRangeM) &&
                unit.LineOfSight(pos, 1000f))
                Report(hq, unit);
        }
    }

    private static void RunEsm(Aircraft aircraft)
    {
        FactionHQ hq = aircraft.NetworkHQ;
        GlobalPosition origin = aircraft.GlobalPosition();
        BattlefieldGrid.GetUnitsInRangeNonAlloc(origin, WatchtowerDomain.EsmRangeM, GridScratch);
        float maxSq = WatchtowerDomain.EsmRangeM * WatchtowerDomain.EsmRangeM;
        for (int i = 0; i < GridScratch.Count; i++)
        {
            Unit unit = GridScratch[i];
            if (unit != null && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != hq &&
                (unit.GlobalPosition() - origin).sqrMagnitude <= maxSq && unit.HasRadarEmission())
                Report(hq, unit);
        }
    }

    private static void Report(FactionHQ hq, Unit unit)
    {
        if (hq != null && unit != null && Reported.Add((hq, unit.persistentID)))
            hq.RpcUpdateTrackingInfo(unit.persistentID);
    }
}
