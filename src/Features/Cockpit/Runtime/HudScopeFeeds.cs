using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Cockpit.Domain.Scope;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal sealed class CargoFeed
{
    private CargoScope cache;
    private readonly CargoLoad[] loads = new CargoLoad[CargoManifestRules.MaxLoads];
    private readonly WeaponInfo[] namedFor = new WeaponInfo[CargoManifestRules.MaxLoads];
    private readonly string[] names = new string[CargoManifestRules.MaxLoads];

    public bool Read(out CargoScope data) { data = cache; return CargoManifestRules.Present(data); }

    public void Clear()
    {
        cache = default;
        System.Array.Clear(namedFor, 0, namedFor.Length);
        System.Array.Clear(names, 0, names.Length);
    }

    public void Update(Aircraft aircraft)
    {
        cache = default;
        cache.Loads = loads;
        if (aircraft == null || aircraft.disabled || aircraft.HasEjected() || aircraft.weaponStations == null ||
            !GameManager.GetLocalAircraft(out Aircraft local) || local != aircraft) return;

        WeaponStation current = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
        WeaponStation focus = null;
        int focusAmmo = 0, focusNumber = 0;
        for (int i = 0; i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation station = aircraft.weaponStations[i];
            CargoKind kind = CargoStationRead.KindOf(station);
            if (kind == CargoKind.None) continue;
            CargoStationRead.ReadAmmo(station, out int ammo, out int max);
            if (kind == CargoKind.Paratroopers || kind == CargoKind.Troops) cache.Troops += ammo;
            else if (kind == CargoKind.Glider) cache.Gliders += ammo;
            else cache.Cargo += ammo;
            if (cache.LoadCount < loads.Length)
            {
                int k = cache.LoadCount++;
                loads[k] = new CargoLoad { Kind = kind, Name = NameOf(k, station.WeaponInfo), Station = i + 1, Ammo = ammo, Max = max, Selected = station == current };
            }

            if (focus == null || station == current || (focus != current && focusAmmo <= 0 && ammo > 0)) { focus = station; focusAmmo = ammo; focusNumber = i + 1; }
        }
        if (focus == null) return;
        cache.Kind = CargoStationRead.KindOf(focus);
        cache.Station = focusNumber;
        CargoStationRead.ReadAmmo(focus, out cache.Ammo, out cache.Max);
        cache.Selected = focus == current;
        cache.Safe = focus.SafetyIsOn(aircraft);
        cache.Reloading = focus.Reloading;
        for (int k = 0; k < cache.LoadCount; k++) if (loads[k].Station == focusNumber) cache.Name = loads[k].Name;
        cache.UsesLandingZone = CargoStationRead.UsesLandingZone(focus);
        cache.ZoneAvailable = LandingZoneState.Available;
        if (!cache.UsesLandingZone || !cache.ZoneAvailable || !LandingZoneState.TryGetLocal(out GlobalPosition zone)) return;

        cache.HasZone = true;
        Vector3 position = aircraft.GlobalPosition().AsVector3();
        Vector2 toZone = new Vector2(zone.x - position.x, zone.z - position.z);
        cache.DistanceM = toZone.magnitude;
        cache.HeightM = position.y - zone.y;
        Vector3 nose = aircraft.transform.forward;
        Vector2 heading = new Vector2(nose.x, nose.z);
        cache.BearingDeg = heading.sqrMagnitude > 1e-4f && cache.DistanceM > 1f ? -Vector2.SignedAngle(heading, toZone) : 0f;
        Vector3 velocity = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;
        Vector2 ground = new Vector2(velocity.x, velocity.z);
        cache.GroundMps = ground.magnitude;
        cache.ClosingMps = cache.DistanceM > 1f ? Vector2.Dot(ground, toZone / cache.DistanceM) : 0f;
        cache.HasReach = cache.Kind == CargoKind.Paratroopers || CargoStationRead.IsHamilcar(focus);
        if (cache.HasReach) cache.ReachM = LandingZoneState.ReachM(cache.Kind == CargoKind.Paratroopers, cache.HeightM);
    }

    private string NameOf(int slot, WeaponInfo info)
    {
        if (info == namedFor[slot] && names[slot] != null) return names[slot];
        namedFor[slot] = info;
        string name = info == null ? "LOAD" : !string.IsNullOrEmpty(info.shortName) ? info.shortName : info.weaponName ?? "LOAD";
        return names[slot] = name.ToUpperInvariant();
    }
}

internal static class MissileCam
{
    public static bool IsOwnMissileView(out Aircraft own, out Missile missile)
    {
        own = null;
        missile = null;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        Aircraft candidate = hud != null ? hud.aircraft : null;
        if (cam == null || candidate == null || candidate.disabled || candidate.HasEjected() || candidate.Player == null || !candidate.Player.IsLocalPlayer) return false;
        if (!(cam.followingUnit is Missile followed) || followed.disabled || followed.owner != candidate) return false;
        if (cam.currentState != cam.orbitState) return false;
        own = candidate;
        missile = followed;
        return true;
    }
}

internal sealed class MissileCamScopeFeed
{
    private readonly MissileTracker tracker;
    private readonly ShotBook book;
    private readonly ShotLedger ledger;
    private readonly float[] pathD = new float[MissilePath.LongSamples], pathA = new float[MissilePath.LongSamples];
    private MissileCamScope cache;
    private bool live, riding, lost, haveLastTarget;
    private int stamp = -1, rideId;
    private float lastSeen;
    private Missile ridden;
    private Unit targetFor;
    private string targetWord;
    private GlobalPosition lastTarget;

    public MissileCamScopeFeed(MissileTracker tracker, ShotBook book, ShotLedger ledger)
    {
        this.tracker = tracker;
        this.book = book;
        this.ledger = ledger;
    }

    public bool Read(out MissileCamScope d)
    {
        if (stamp != Time.frameCount)
        {
            stamp = Time.frameCount;
            live = Build();
        }
        d = cache;
        return live;
    }

    private bool Build()
    {
        float now = Time.unscaledTime;
        bool view = MissileCam.IsOwnMissileView(out _, out Missile m);
        if (!view) m = Newest();
        if (m != null)
        {
            book.Track(now);
            ShotRec rec = book.Ensure(m, now);
            if (rec == null) return false;
            Ride(m, rec, now, view);
            riding = true;
            lost = false;
            lastSeen = now;
            return true;
        }
        if (riding)
        {
            riding = false;
            lost = ridden == null || ridden.disabled;
            ridden = null;
        }
        if (!lost || now - lastSeen > MissileCamMath.LostSeconds)
        {
            lost = false;
            return false;
        }
        cache.Mode = CamMode.Lost;
        cache.Lost = true;
        cache.LostS = now - lastSeen;
        int li = ledger.IndexOf(rideId);
        cache.Result = li >= 0 ? ledger.State(li) : ShotState.Empty;
        return true;
    }

    private Missile Newest()
    {
        var list = tracker.Missiles;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i] != null && !list[i].disabled) return list[i];
        return null;
    }

    private void Ride(Missile m, ShotRec rec, float now, bool view)
    {
        var list = tracker.Missiles;
        int at = -1;
        for (int i = 0; i < list.Count && at < 0; i++) if (ReferenceEquals(list[i], m)) at = i;
        if (!ReferenceEquals(m, ridden))
        {
            ridden = m;
            rideId = rec.Id;
            haveLastTarget = false;
            targetFor = null;
            targetWord = null;
        }
        Transform t = m.transform;
        GlobalPosition here = t.position.ToGlobalPosition();
        Unit target = ShotBook.TargetOf(m);
        bool hasTarget = target != null;
        float range = float.NaN, closure = float.NaN, tti = float.NaN;
        if (hasTarget)
        {
            lastTarget = target.transform.position.ToGlobalPosition();
            haveLastTarget = true;
            if (!ReferenceEquals(target, targetFor))
            {
                targetFor = target;
                targetWord = target.definition != null && !string.IsNullOrEmpty(target.definition.unitName) ? target.definition.unitName.ToUpperInvariant() : "TGT";
            }
            Vector3 los = target.transform.position - t.position;
            range = los.magnitude;
            Vector3 own = m.rb != null ? m.rb.velocity : Vector3.zero, theirs = target.rb != null ? target.rb.velocity : Vector3.zero;
            closure = range > 1f ? -Vector3.Dot(theirs - own, los / range) : float.NaN;
            tti = ShotMath.TimeToGo(range, closure);
        }

        float ex = 0f, ey = 0f;
        if (haveLastTarget)
        {
            Vector3 local = t.InverseTransformDirection(lastTarget - here);
            MissileCamMath.Error(local.x, local.y, local.z, out ex, out ey);
        }
        bool locked = ShotBook.Locked(rec, m, hasTarget);

        int n = 0;
        for (; n < rec.Path.LongCount; n++)
        {
            rec.Path.Long(n, out float x, out float y, out float z);
            pathD[n] = Flat(x - rec.Launch.X, z - rec.Launch.Z);
            pathA[n] = y;
        }

        ShotRec next = view && list.Count > 1 && at >= 0 && list[(at + 1) % list.Count] != null ? book.Ensure(list[(at + 1) % list.Count], now) : null;
        cache = new MissileCamScope
        {
            Index = at, Count = list.Count, Weapon = rec.Short, Full = rec.Full, Seeker = rec.Seeker, Target = targetWord, Next = next?.Short,
            Mode = MissileCamMath.ModeOf(rec.Arh, rec.EverPitbull, locked, hasTarget), HasTarget = hasTarget, HasLast = haveLastTarget, ErrXDeg = ex, ErrYDeg = ey, ConeDeg = rec.ConeDeg,
            PitchDeg = Mathf.Asin(Mathf.Clamp(t.forward.y, -1f, 1f)) * Mathf.Rad2Deg, RollDeg = Attitude.Bank(t.right.y, t.up.y), HeadingDeg = t.eulerAngles.y,
            RangeM = range, ClosureMps = closure, TtiS = tti,
            TapeTopM = rec.MaxRangeM, ActiveAtM = !rec.Arh ? float.NaN : rec.EverPitbull ? rec.PitbullRangeM : rec.ActiveRangeM, ActivePassed = rec.EverPitbull,
            Phase = ShotMath.PhaseOf(rec.Bomb, m.EngineOn(), m.timeSinceSpawn, m.boosterIsAttached, locked, range),
            BurnLeftS = m.EngineOn() ? Mathf.Max(0f, m.GetRemainingBurnTime()) : 0f, BurnTotalS = Mathf.Max(0f, m.GetTotalBurnTime()),
            PathCount = n, PathD = pathD, PathA = pathA, NowD = Flat(here.x - rec.Launch.X, here.z - rec.Launch.Z), NowA = here.y,
            HasTargetPlace = haveLastTarget, TargetD = haveLastTarget ? Flat(lastTarget.x - rec.Launch.X, lastTarget.z - rec.Launch.Z) : 0f, TargetA = haveLastTarget ? lastTarget.y : 0f,
            Result = ShotState.InFlight,
        };
    }

    private static float Flat(float dx, float dz) => Mathf.Sqrt(dx * dx + dz * dz);

    public void Clear()
    {
        live = riding = lost = false;
        ridden = null;
        targetFor = null;
        stamp = -1;
    }
}

internal sealed class MissileFeedCamera
{
    private const int Width = 320, Height = 180;
    private const float Fps = 15f, FieldOfView = 45f, HoldSeconds = 1.5f;

    private readonly FeedCamera feed = new FeedCamera("BoscaliMissileFeed", Width, Height, FeedLook.Seeker, pointFilter: false) { Fps = Fps, FieldOfView = FieldOfView };
    private Missile riding;

    internal static bool CardOnScreen = true;
    private float lostAt = -1f;

    public Texture Texture { get; private set; }

    public string Name { get; private set; }

    public bool Lost => lostAt >= 0f;

    public float RangeM
    {
        get
        {
            Unit target = riding != null && !riding.disabled ? ShotBook.TargetOf(riding) : null;
            return target != null ? Vector3.Distance(riding.transform.position, target.transform.position) : float.NaN;
        }
    }

    public void Guidance(out float rangeM, out float closureMps, out float ttiS)
    {
        rangeM = closureMps = ttiS = float.NaN;
        Unit target = riding != null && !riding.disabled ? ShotBook.TargetOf(riding) : null;
        if (target == null) return;
        Vector3 los = target.transform.position - riding.transform.position;
        rangeM = los.magnitude;
        if (rangeM <= 1f) return;
        Vector3 own = riding.rb != null ? riding.rb.velocity : Vector3.zero, theirs = target.rb != null ? target.rb.velocity : Vector3.zero;
        closureMps = -Vector3.Dot(theirs - own, los / rangeM);
        ttiS = BoscaliSummer.Features.Cockpit.Domain.Scope.ShotMath.TimeToGo(rangeM, closureMps);
    }

    public void Tick(IReadOnlyList<Missile> live, bool allowed, float now)
    {
        if (!allowed)
        {
            feed.Idle();
            riding = null;
            Texture = null;
            lostAt = -1f;
            return;
        }

        Missile last = null;
        for (int i = live.Count - 1; last == null && i >= 0; i--)
            if (live[i] != null && !live[i].disabled) last = live[i];

        if (last == null)
        {
            feed.Idle();
            riding = null;
            if (Texture == null) { lostAt = -1f; }
            else if (lostAt < 0f) lostAt = now;
            else if (now - lostAt > HoldSeconds) { Texture = null; lostAt = -1f; }
            return;
        }

        Transform t = last.transform;
        if (CardOnScreen) { if (!feed.Shoot(t.position + t.forward * (last.maxRadius + 0.5f), t.rotation, now)) { Texture = null; return; } }
        else feed.Idle();
        if (!ReferenceEquals(last, riding))
        {
            riding = last;
            WeaponInfo info;
            try { info = last.GetWeaponInfo(); }
            catch (Exception ex) { ModLog.WarnOnce("Hud.MissileFeedCamera.WeaponInfo", ex); info = null; }
            Name = ShotBook.Short(info);
        }
        lostAt = -1f;
        Texture = feed.Texture;
    }

    public void Release()
    {
        feed.Release();
        CardOnScreen = true;
        riding = null;
        Texture = null;
        Name = null;
        lostAt = -1f;
    }
}

internal sealed class MissileView
{
    private const float PovFov = 55f;
    private const float PovNearClip = 0.5f;

    private readonly MissilePovState povState;
    private Missile current;
    private Unit returnTo;
    private CameraBaseState returnState;
    private int index = -1;
    private bool exiting;

    public MissileView() => povState = new MissilePovState(this);

    public bool Active => current != null;

    public Missile Current => current;

    public int Index => index;

    public bool Enter(IReadOnlyList<Missile> missiles)
    {
        if (missiles == null || missiles.Count == 0) return false;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return false;
        Missile latest = LastLive(missiles);
        if (latest == null) return false;
        if (current == null)
        {
            returnTo = cam.followingUnit != null ? cam.followingUnit : LocalAircraft();
            returnState = cam.currentState != povState ? cam.currentState : cam.cockpitState;
        }
        return Follow(cam, missiles, IndexOf(missiles, latest));
    }

    public bool Next(IReadOnlyList<Missile> missiles) => Step(missiles, 1, index >= 0 ? index : 0);

    public bool Prev(IReadOnlyList<Missile> missiles) => Step(missiles, -1, index >= 0 ? index : 0);

    public void Exit()
    {
        if (exiting) return;
        exiting = true;
        try
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            Missile was = current;
            Unit backUnit = returnTo;
            CameraBaseState backState = returnState;
            if (was != null) was.onDisableUnit -= OnFollowedDisabled;
            current = null;
            index = -1;
            returnTo = null;
            returnState = null;
            if (cam == null) return;

            bool owned = was == null || cam.followingUnit == was || cam.followingUnit == null || cam.currentState == povState;
            if (!owned) return;
            Unit target = backUnit != null && !backUnit.disabled ? backUnit : LocalAircraft();
            if (target != null && !target.disabled)
            {
                cam.SetFollowingUnit(target);
                CameraBaseState state = backState != null && backState != povState ? backState : cam.cockpitState;
                if (state != null && cam.currentState != state) cam.SwitchState(state);
            }
        }
        finally
        {
            exiting = false;
        }
    }

    public void Tick(IReadOnlyList<Missile> missiles)
    {
        if (current == null) return;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null)
        {
            current.onDisableUnit -= OnFollowedDisabled;
            current = null;
            index = -1;
            returnTo = null;
            returnState = null;
            return;
        }
        int at = IndexOf(missiles, current);
        if (current.disabled || at < 0)
        {
            Exit();
            return;
        }
        if (cam.followingUnit != current || cam.currentState != povState)
        {
            current.onDisableUnit -= OnFollowedDisabled;
            current = null;
            index = -1;
            returnTo = null;
            returnState = null;
            return;
        }
        index = at;
    }

    private void OnFollowedDisabled(Unit unit)
    {
        if (ReferenceEquals(unit, current)) Exit();
    }

    private bool Step(IReadOnlyList<Missile> missiles, int delta, int start)
    {
        if (missiles == null || missiles.Count == 0) return false;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null) return false;
        int count = missiles.Count;
        for (int step = 1; step <= count; step++)
        {
            int next = (start + delta * step) % count;
            if (next < 0) next += count;
            Missile candidate = missiles[next];
            if (candidate == null || candidate.disabled) continue;
            return Follow(cam, missiles, next);
        }
        return false;
    }

    private bool Follow(CameraStateManager cam, IReadOnlyList<Missile> missiles, int at)
    {
        if (at < 0 || at >= missiles.Count) return false;
        Missile m = missiles[at];
        if (m == null || m.disabled) return false;
        if (current == null)
        {
            returnTo = cam.followingUnit != null ? cam.followingUnit : LocalAircraft();
            returnState = cam.currentState != povState ? cam.currentState : cam.cockpitState;
        }
        else
        {
            current.onDisableUnit -= OnFollowedDisabled;
        }
        current = m;
        index = at;
        cam.SetFollowingUnit(m);

        m.onDisableUnit += OnFollowedDisabled;
        cam.SwitchState(povState);
        return true;
    }

    private static Aircraft LocalAircraft() =>
        GameManager.GetLocalAircraft(out Aircraft local) && local != null && !local.disabled ? local : null;

    private static Missile LastLive(IReadOnlyList<Missile> missiles)
    {
        for (int i = missiles.Count - 1; i >= 0; i--)
            if (missiles[i] != null && !missiles[i].disabled) return missiles[i];
        return null;
    }

    private static int IndexOf(IReadOnlyList<Missile> missiles, Missile m)
    {
        if (missiles == null) return -1;
        for (int i = 0; i < missiles.Count; i++)
            if (ReferenceEquals(missiles[i], m)) return i;
        return -1;
    }

    private sealed class MissilePovState : CameraBaseState
    {
        private readonly MissileView owner;
        private bool hidMap;

        public MissilePovState(MissileView owner) => this.owner = owner;

        public override void EnterState(CameraStateManager cam)
        {
            if (cam.followingUnit != null) cam.followingUnit.SetDoppler(false);
            cam.cameraPivot.SetParent(Datum.origin);
            cam.transform.SetParent(cam.cameraPivot);
            cam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            cam.mainCamera.nearClipPlane = PovNearClip;
            cam.mainCamera.fieldOfView = PovFov;
            CameraStateManager.cameraMode = CameraMode.orbit;
            FlightHud.EnableCanvas(false);
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && map.gameObject.activeSelf && !DynamicMap.mapMaximized)
            {
                hidMap = true;
                DynamicMap.EnableCanvas(false);
            }
            SnapPose(cam);
        }

        public override void LeaveState(CameraStateManager cam)
        {
            cam.mainCamera.fieldOfView = cam.desiredFOV;
            if (hidMap)
            {
                hidMap = false;
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map != null && !DynamicMap.mapMaximized) DynamicMap.EnableCanvas(true);
            }
        }

        public override void UpdateState(CameraStateManager cam)
        {
            Missile m = owner.current;
            if (m == null || m.disabled)
            {
                owner.Exit();
                return;
            }
            SnapPose(cam);
        }

        public override void FixedUpdateState(CameraStateManager cam) { }

        private void SnapPose(CameraStateManager cam)
        {
            Missile m = owner.current;
            if (m == null || m.disabled) return;
            Transform t = m.transform;
            cam.cameraPivot.SetPositionAndRotation(t.position + t.forward * (m.maxRadius + 0.5f), t.rotation);
            cam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            cam.cameraVelocity = m.rb != null ? m.rb.velocity : Vector3.zero;
        }
    }
}

internal sealed class ShotRec
{
    public int Id;
    public Missile Ref;
    public bool Bomb;

    public bool Arh, Radar;

    public float ConeDeg, ActiveRangeM;
    public string Short, Full, Seeker;
    public Unit FirstTarget;

    public bool Lost;
    public float LostAt, PitbullAt = float.NaN, PitbullRangeM = float.NaN, EndedAt = float.NaN;
    public bool EverPitbull;
    public GPos Launch;

    public float MaxRangeM;
    public readonly MissilePath Path = new MissilePath();
    public readonly float[] TrailOut = new float[MissilePath.RecentSamples * 3];
    public bool Ended => !float.IsNaN(EndedAt);
}

internal sealed class ShotBook
{
    private const float KeepEndedS = 10f;
    private const int MaxRecs = 24;


    private readonly ShotLedger ledger;
    private readonly List<ShotRec> recs = new List<ShotRec>(8);
    private int stamp = -1;

    public ShotBook(ShotLedger ledger) { this.ledger = ledger; }

    public IReadOnlyList<ShotRec> Recs => recs;

    public ShotRec Of(int id)
    {
        for (int i = 0; i < recs.Count; i++) if (recs[i].Id == id) return recs[i];
        return null;
    }

    public ShotRec Ensure(Missile m, float now) => Of(m.GetInstanceID()) ?? Launched(m, m.GetWeaponInfo(), now);

    public ShotRec Launched(Missile m, WeaponInfo info, float now)
    {
        if (m == null || (recs.Count >= MaxRecs && !Prune())) return null;
        string seeker;
        try { seeker = m.GetSeekerType() ?? ""; }
        catch (Exception ex) { ModLog.WarnOnce("Hud.ShotBook.SeekerType", ex); seeker = ""; }
        var rec = new ShotRec
        {
            Id = m.GetInstanceID(), Ref = m, Bomb = info != null && info.bomb, Short = Short(info), Seeker = seeker.Trim().ToUpperInvariant(),
            Full = info != null && !string.IsNullOrEmpty(info.weaponName) ? info.weaponName.ToUpperInvariant() : Short(info), FirstTarget = TargetOf(m),
        };
        GlobalPosition at = m.transform.position.ToGlobalPosition();
        rec.Launch = new GPos(at.x, at.y, at.z);
        rec.Path.Add(now, at.x, at.y, at.z);
        MissileSeeker s = m.GetComponent<MissileSeeker>();
        if (s is ARHSeeker arh)
        {
            rec.Arh = rec.Radar = true;
            rec.ConeDeg = arh.maxTrackingAngle;
            rec.ActiveRangeM = arh.terminalRange;
        }
        else if (s is SARHSeeker sarh)
        {
            rec.Radar = true;
            rec.ConeDeg = sarh.seekerAngle;
        }
        recs.Add(rec);
        return rec;
    }

    public static string Short(WeaponInfo info) =>
        info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName.ToUpperInvariant() : info != null && !string.IsNullOrEmpty(info.weaponName) ? info.weaponName.ToUpperInvariant() : "MSL";

    public void Track(float now)
    {
        if (stamp == Time.frameCount) return;
        stamp = Time.frameCount;
        for (int i = recs.Count - 1; i >= 0; i--)
        {
            ShotRec r = recs[i];
            Missile m = r.Ref;
            if (m == null || m.disabled)
            {
                if (!r.Ended) r.EndedAt = now;
                else if (now - r.EndedAt > KeepEndedS) recs.RemoveAt(i);
                continue;
            }
            GlobalPosition at = m.transform.position.ToGlobalPosition();
            r.Path.Add(now, at.x, at.y, at.z);
            Unit target = TargetOf(m);
            if (target != null)
            {
                if (r.FirstTarget == null) r.FirstTarget = target;
                r.MaxRangeM = Mathf.Max(r.MaxRangeM, Vector3.Distance(m.transform.position, target.transform.position));
            }
            if (r.Arh && !r.EverPitbull && Locked(r, m, target != null))
            {
                r.EverPitbull = true;
                r.PitbullAt = now;
                r.PitbullRangeM = Vector3.Distance(m.transform.position, target.transform.position);
            }
            bool lost = ShotMath.LostTarget(r.Bomb, r.FirstTarget != null && !r.FirstTarget.disabled, ReferenceEquals(target, r.FirstTarget));
            if (lost == r.Lost) continue;
            r.Lost = lost;
            r.LostAt = now;
            ledger.MarkLost(r.Id, lost);
        }
    }

    private bool Prune()
    {
        int oldest = -1;
        for (int i = 0; i < recs.Count; i++)
            if (recs[i].Ended && (oldest < 0 || recs[i].EndedAt < recs[oldest].EndedAt)) oldest = i;
        if (oldest >= 0) recs.RemoveAt(oldest);
        return oldest >= 0;
    }

    public void Clear() => recs.Clear();

    public static Unit TargetOf(Missile m)
    {
        Unit t = m != null ? m.target : null;
        return t != null && !t.disabled ? t : null;
    }

    public static bool Locked(ShotRec r, Missile m, bool hasTarget) => ShotMath.SeekerLocked(r.Radar, m.seekerMode == Missile.SeekerMode.activeLock, hasTarget);
}

internal sealed class ShotScopeFeed
{
    private const int MaxShots = ShotLedger.Capacity, MaxTargets = 6, MaxResults = 8, NameCache = 8;

    private readonly ShotBook book;
    private readonly ShotLedger ledger;
    private readonly ShotMissile[] shots = new ShotMissile[MaxShots];
    private readonly ShotTarget[] targets = new ShotTarget[MaxTargets];
    private readonly int[] targetIds = new int[MaxTargets], slots = new int[ShotLedger.Capacity], nameIds = new int[NameCache];
    private readonly string[] names = new string[NameCache];
    private readonly ShotResult[] results = new ShotResult[MaxResults];
    private readonly ShotCell[] cells = new ShotCell[ShotLedger.Capacity];
    private ShotScope cache;
    private bool live;
    private int stamp = -1, targetCount, nameNext;
    private Aircraft aircraft;

    public ShotScopeFeed(ShotBook book, ShotLedger ledger)
    {
        this.book = book;
        this.ledger = ledger;
    }

    public void Update(Aircraft hud)
    {
        aircraft = hud;
        stamp = -1;
    }

    public bool Read(out ShotScope data)
    {
        if (stamp != Time.frameCount)
        {
            stamp = Time.frameCount;
            live = Build();
        }
        data = cache;
        return live;
    }

    private bool Build()
    {
        cache = default;
        if (aircraft == null || aircraft.disabled) return false;
        float now = Time.unscaledTime;
        book.Track(now);
        Transform own = aircraft.transform;
        GlobalPosition og = own.position.ToGlobalPosition();
        var frame = new PlanFrame(og.x, og.z, own.eulerAngles.y);
        targetCount = 0;
        int n = 0;
        float needM = 0f;

        for (int r = 0; r < book.Recs.Count && n < MaxShots; r++)
        {
            ShotRec rec = book.Recs[r];
            Missile m = rec.Ref;
            if (rec.Ended || m == null || m.disabled) continue;
            int li = ledger.IndexOf(rec.Id);
            if (li < 0 || ledger.State(li) != ShotState.InFlight) continue;
            shots[n++] = ShotOf(rec, m, og, frame, now, ref needM);
        }
        int lead = ShotMath.Lead(shots, n);

        int rc = 0;
        int count = ledger.InOrder(slots);
        for (int k = 0; k < count; k++)
        {
            int i = slots[k];
            ShotState st = ledger.State(i);
            bool inFlight = st == ShotState.InFlight;
            float age = inFlight ? 0f : now - ledger.Time(i), frac = 0f;
            if (inFlight) for (int s = 0; s < n; s++) if (shots[s].Id == ledger.Id(i)) frac = shots[s].Progress;
            cells[k] = new ShotCell { Id = ledger.Id(i), Name = ledger.Name(i), State = st, Frac = frac, AgeS = age };
            if (inFlight || age > ShotMath.ResultS || rc >= MaxResults) continue;
            if (!ledger.TryPlace(i, out float px, out float py, out float pz) && !LastKnown(ledger.Id(i), out px, out py, out pz)) continue;
            results[rc++] = new ShotResult { State = st, AgeS = age, Pos = new GPos(px, py, pz) };
            needM = Mathf.Max(needM, Flat(px - og.x, pz - og.z));
        }
        if (n == 0 && rc == 0) return false;

        AddSelectedTargets();
        cache = new ShotScope
        {
            Frame = frame, OwnAltM = og.y, MissileCount = n, Missiles = shots, TargetCount = targetCount, Targets = targets, ResultCount = rc, Results = results, CellCount = count, Cells = cells,
            NeedKm = Math.Max(1f, needM / 1000f),
        };
        if (lead >= 0 && shots[lead].Target >= 0)
        {
            ShotTarget t = targets[shots[lead].Target];
            frame.Polar(t.Pos.X, t.Pos.Z, out float brg, out float rng);
            cache.HasLead = true;
            cache.LeadName = t.Name;
            cache.LeadBearingDeg = brg;
            cache.LeadRangeM = rng;
        }
        return true;
    }

    private static float Flat(float dx, float dz) => Mathf.Sqrt(dx * dx + dz * dz);

    private ShotMissile ShotOf(ShotRec rec, Missile m, GlobalPosition og, in PlanFrame frame, float now, ref float needM)
    {
        GlobalPosition g = m.transform.position.ToGlobalPosition();
        Vector3 velocity = m.rb != null ? m.rb.velocity : Vector3.zero;
        Unit target = ShotBook.TargetOf(m);
        bool hasAim = false;
        GPos aim = default;
        float range = float.NaN, closure = float.NaN, tti = float.NaN;
        if (target != null)
        {
            GlobalPosition tg = target.transform.position.ToGlobalPosition();
            aim = new GPos(tg.x, tg.y, tg.z);
            hasAim = true;
            Vector3 los = target.transform.position - m.transform.position;
            range = los.magnitude;
            Vector3 tv = target.rb != null ? target.rb.velocity : Vector3.zero;
            closure = range > 1f ? -Vector3.Dot(tv - velocity, los / range) : float.NaN;

            tti = rec.Bomb ? ShotMath.FallTime(g.y - tg.y, velocity.y) : ShotMath.TimeToGo(range, closure);
        }
        else if (rec.Bomb)
        {
            float height = Mathf.Max(0f, g.y - (og.y - aircraft.radarAlt)), fall = ShotMath.FallTime(height, velocity.y), reach = Flat(velocity.x, velocity.z) * fall;
            aim = new GPos(g.x + velocity.x * fall, g.y - height, g.z + velocity.z * fall);
            hasAim = true;
            range = Mathf.Sqrt(reach * reach + height * height);
            tti = fall;
        }
        ShotPhase phase = ShotMath.PhaseOf(rec.Bomb, m.EngineOn(), m.timeSinceSpawn, m.boosterIsAttached, ShotBook.Locked(rec, m, target != null), range);

        needM = Mathf.Max(needM, Flat(g.x - og.x, g.z - og.z));
        if (hasAim) needM = Mathf.Max(needM, Flat(aim.X - og.x, aim.Z - og.z));

        int tn = 0;
        for (; tn < rec.Path.RecentCount; tn++)
            rec.Path.Recent(tn, out rec.TrailOut[3 * tn], out rec.TrailOut[3 * tn + 1], out rec.TrailOut[3 * tn + 2]);
        return new ShotMissile
        {
            Id = rec.Id, Short = rec.Short, Full = rec.Full, Kind = rec.Bomb ? ShotKind.Bomb : ShotKind.Missile, Phase = phase, Arh = rec.Arh, Pitbull = rec.EverPitbull,
            PitbullS = rec.EverPitbull ? now - rec.PitbullAt : 999f, Ghost = rec.Lost, GhostS = rec.Lost ? now - rec.LostAt : 0f, Pos = new GPos(g.x, g.y, g.z),
            HeadingDeg = Scalar.Wrap360(Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg - frame.HeadingDeg),

            Target = target != null && !rec.Lost ? TargetIndex(target, true) : -1, HasAim = hasAim, Aim = aim, RangeM = range, ClosureMps = closure, TtiS = tti,
            Progress = hasAim ? ShotMath.Progress(Vector3.Distance(new Vector3(g.x, g.y, g.z), new Vector3(rec.Launch.X, rec.Launch.Y, rec.Launch.Z)), range) : 0f,
            Trail = rec.TrailOut, TrailCount = tn,
        };
    }

    private int TargetIndex(Unit u, bool hot)
    {
        int id = u.GetInstanceID();
        for (int i = 0; i < targetCount; i++)
            if (targetIds[i] == id) { if (hot) targets[i].Hot = true; return i; }
        if (targetCount >= MaxTargets) return -1;
        GlobalPosition g = u.transform.position.ToGlobalPosition();
        Vector3 v = u.rb != null ? u.rb.velocity : Vector3.zero;
        targetIds[targetCount] = id;
        targets[targetCount] = new ShotTarget { Id = id, Name = NameOf(u, id), Air = u is Aircraft || u is Missile, Hot = hot, Pos = new GPos(g.x, g.y, g.z), VelX = v.x, VelZ = v.z };
        return targetCount++;
    }

    private string NameOf(Unit u, int id)
    {
        for (int i = 0; i < NameCache; i++) if (nameIds[i] == id && names[i] != null) return names[i];
        int at = nameNext++ % NameCache;
        nameIds[at] = id;
        return names[at] = u.definition != null && !string.IsNullOrEmpty(u.definition.unitName) ? u.definition.unitName.ToUpperInvariant() : "TGT";
    }

    private void AddSelectedTargets()
    {
        var list = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
        for (int i = 0; list != null && i < list.Count; i++)
            if (list[i] != null && !list[i].disabled) TargetIndex(list[i], false);
    }

    private bool LastKnown(int id, out float x, out float y, out float z)
    {
        x = y = z = 0f;
        ShotRec rec = book.Of(id);
        if (rec == null || rec.Path.RecentCount == 0) return false;
        rec.Path.Recent(rec.Path.RecentCount - 1, out x, out y, out z);
        return true;
    }

    public void Clear()
    {
        live = false;
        aircraft = null;
        stamp = -1;
    }
}

internal sealed class StoresFeed
{


    private readonly StoreStation[] stations = new StoreStation[StoresScope.MaxStations];
    private readonly string[] names = new string[StoresScope.MaxStations];
    private readonly int[] icons = new int[StoresScope.MaxStations];
    private readonly WeaponInfo[] namedFor = new WeaponInfo[StoresScope.MaxStations];
    private readonly bool[] namedCargo = new bool[StoresScope.MaxStations];
    private readonly CapacitorTrend trend = new CapacitorTrend();
    private StoresScope cache;
    private bool valid;

    public bool Read(out StoresScope data)
    {
        data = cache;
        return valid;
    }

    public void Update(Aircraft aircraft, BoardFrame frame, CombatHUD combat)
    {
        cache = default;
        valid = false;
        if (aircraft == null || aircraft.disabled) { trend.Reset(); return; }
        cache.Stations = stations;
        cache.Selected = -1;
        cache.Cm = frame.Cm;
        cache.CmCount = frame.CmCount;
        if (aircraft.weaponManager != null && aircraft.weaponStations != null) Stations(aircraft, aircraft.weaponManager, combat);
        Capacitor(aircraft, frame.Now);
        valid = cache.Selected >= 0 || cache.CmCount > 0 || cache.HasCap;
    }

    private void Stations(Aircraft aircraft, WeaponManager manager, CombatHUD combat)
    {
        List<WeaponStation> list = aircraft.weaponStations;
        WeaponStation current = manager.currentWeaponStation;
        float level = Time.timeSinceLevelLoad;
        int count = 0, slot = 0;

        for (int i = 0; i < list.Count && count < stations.Length; i++)
        {
            WeaponStation s = list[i];
            WeaponInfo info = s != null ? s.WeaponInfo : null;
            if (info == null) continue;
            var flags = new WeaponFlags
            {
                Gun = info.gun, Energy = info.energy, Bomb = info.bomb || info.glideBomb, Missile = info.missile, Jammer = info.jammer,
                Cargo = info.cargo || info.troops || info.sling, Launcher = s.Weapons.Count > 0 && s.Weapons[0] is MissileLauncher,
                AntiAir = info.effectiveness.antiAir, AntiSurface = info.effectiveness.antiSurface,
            };
            StoreClass cls = StoresMath.ClassOf(flags);
            CargoStationRead.ReadAmmo(s, out int ammo, out int max);
            var q = new StoreStation
            {
                Class = cls, Name = NameOf(count, s, info), Ammo = ammo, Max = max, Slot = cls == StoreClass.Gun ? 0 : ++slot,
                Reloading = s.Reloading, ReloadElapsed = float.NaN, ReloadLeftS = float.NaN, FiredAgeS = level - s.LastFiredTime, Icon = icons[count],
            };
            if (s.Reloading) Reload(s, ref q);
            stations[count] = q;
            if (ReferenceEquals(s, current))
            {
                cache.Selected = count;
                cache.Safe = s.SafetyIsOn(aircraft);
                cache.Link = manager.HasMultipleGuns() && manager.gunsLinked;
                cache.TurretAuto = s.HasTurret() && combat != null && combat.turretAutoControl;
                cache.Targets = manager.GetTargetList()?.Count ?? 0;
                cache.Salvo = Salvo(info);
                cache.InRange = InRange(cache.Safe, cache.Targets, combat);
            }
            count++;
        }
        cache.StationCount = count;
    }

    internal static bool Salvo(WeaponInfo info) => !info.gun && !info.sling && info.fireInterval != 0f;

    internal static bool InRange(bool safe, int targets, CombatHUD combat) =>
        !safe && targets > 0 && combat != null && combat.weaponState is HUDMissileState ms && ms.allRequirementsMet;

    private string NameOf(int index, WeaponStation s, WeaponInfo info)
    {
        if (!ReferenceEquals(namedFor[index], info) || namedCargo[index] != s.Cargo || names[index] == null)
        {
            namedFor[index] = info;
            namedCargo[index] = s.Cargo;
            icons[index] = StoreIcons.Id(info.weaponIcon);
            names[index] = (s.Cargo ? "Cargo (" + info.weaponName + ")" : info.weaponName ?? "").ToUpperInvariant();
        }
        return names[index];
    }

    private static void Reload(WeaponStation s, ref StoreStation q)
    {
        if (s.Weapons.Count == 0) return;
        float progress = Mathf.Clamp01(s.GetReloadStatusMax());
        float total;
        if (s.Weapons[0] is Gun gun)
        {
            total = gun.reloadTime;
            q.ReloadElapsed = 1f - progress;
            if (total > 0f) q.ReloadLeftS = progress * total;
        }
        else if (s.Weapons[0] is MissileLauncher launcher)
        {
            total = launcher.reloadTime;
            q.ReloadElapsed = progress;
            if (total > 0f) q.ReloadLeftS = (1f - progress) * total;
        }
    }

    private void Capacitor(Aircraft aircraft, float now)
    {
        PowerSupply supply = aircraft.GetPowerSupply();
        if (supply == null || supply.Users <= 0) { trend.Reset(); return; }
        float kj = supply.GetChargeKJ(), max = supply.maxCharge;
        if (!(max > 0f))
        {
            float share = supply.GetCharge();
            max = share > 0.001f ? kj / share : kj;
        }
        cache.HasCap = true;
        cache.CapKj = kj;
        cache.CapMaxKj = max;
        cache.CapRate = trend.Push(now, kj);
    }

    public void Clear()
    {
        valid = false;
        trend.Reset();
        Array.Clear(namedFor, 0, namedFor.Length);
        Array.Clear(names, 0, names.Length);
        Array.Clear(namedCargo, 0, namedCargo.Length);
        Array.Clear(icons, 0, icons.Length);
    }
}

internal sealed class SystemsFeed
{
    private const float CloudCover = 0.3f;

    private SystemsScope cache;
    private bool valid;

    public bool Read(out SystemsScope data)
    {
        data = cache;
        return valid;
    }

    public void Update(Aircraft aircraft, BoardFrame frame)
    {
        valid = false;
        if (aircraft == null || !frame.Fuel.Valid) return;
        cache.Damage = frame.Damage;
        cache.Fuel = frame.Fuel;
        cache.HeadingDeg = aircraft.transform.eulerAngles.y;
        cache.Units = frame.Units;
        cache.G = AircraftReadout.LoadFactor(aircraft);
        cache.GLimit = AircraftReadout.GLimit(aircraft);

        cache.HasWind = false;
        if (WeatherState.TryGetEnvironment(out FlightEnvironmentSnapshot snapshot) && snapshot.ValidWeather)
        {
            Vector3 wind = snapshot.WindWorldMps;
            cache.HasWind = true;
            cache.WindMps = new Vector2(wind.x, wind.z).magnitude;
            cache.WindFromDeg = (Mathf.Atan2(wind.x, wind.z) * Mathf.Rad2Deg + 180f + 360f) % 360f;
            cache.GustMps = snapshot.GustMps;
            cache.Turb01 = snapshot.Turbulence01;
            cache.TempC = snapshot.TemperatureC;
        }
        else cache.GustMps = cache.Turb01 = cache.TempC = 0f;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        cache.TodH = level != null ? Mathf.Repeat(level.NetworktimeOfDay, 24f) : float.NaN;

        cache.ClockS = MissionTimeSource.Now();
        bool squad = WingRosterState.RosterAvailable;
        cache.Heat = squad ? WingRosterState.Heat : float.NaN;
        cache.AcesInbound = squad && WingRosterState.HuntActive;
        cache.HasCloud = cache.InCloud = false;
        {
            GlobalPosition at = aircraft.transform.position.ToGlobalPosition();
            if (WeatherState.TrySample(at.x, at.z, out WeatherViewSample sky))
            {
                cache.HasCloud = true;
                cache.Cover = sky.Cover;
                cache.CloudBaseM = sky.CloudBase;
                cache.Rain01 = sky.Rain01;
                cache.InCloud = sky.Cover >= CloudCover && at.y >= sky.CloudBase && at.y <= sky.CloudTop;
            }
        }
        valid = true;
    }

    public void Clear() => valid = false;
}

internal sealed class ThreatScopeFeed
{
    private const float SamEvery = 1f;

    private readonly ThreatWatch watch;
    private readonly ThreatMissile[] missiles = new ThreatMissile[8];
    private readonly ThreatEmitter[] emitters = new ThreatEmitter[8];
    private readonly AirDefenceRing[] rings = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
    private ThreatScope cache;
    private bool live;
    private int stamp = -1;
    private Aircraft aircraft;
    private CmStation[] cm;
    private int cmCount, samRings;
    private bool hasSam;
    private float nextSam;

    public ThreatScopeFeed(ThreatWatch watch) { this.watch = watch; }

    public void Update(Aircraft hud, BoardFrame frame)
    {
        aircraft = hud;
        cm = frame.Cm;
        cmCount = frame.CmCount;
        stamp = -1;
    }

    public bool Read(out ThreatScope data)
    {
        if (stamp != Time.frameCount)
        {
            stamp = Time.frameCount;
            live = Build();
        }
        data = cache;
        return live;
    }

    private bool Build()
    {
        cache = default;
        if (aircraft == null || aircraft.disabled) return false;
        float now = Time.unscaledTime;
        watch.Fill(aircraft, now, missiles, out int mc, emitters, out int ec);
        if (mc == 0 && ec == 0) return false;
        Sam(now);
        cache = new ThreatScope { MissileCount = mc, Missiles = missiles, EmitterCount = ec, Emitters = emitters, Cm = cm, CmCount = cmCount, HasSam = hasSam, SamRings = samRings };
        return true;
    }

    private void Sam(float now)
    {
        if (now < nextSam) return;
        nextSam = now + SamEvery;
        hasSam = false;
        samRings = 0;
        ThreatPictureService picture = ThreatPictureService.Active;
        FactionHQ hq = aircraft.NetworkHQ;
        if (picture == null || hq == null) return;
        int observer = hq.GetInstanceID();
        if (!picture.IsReady(observer)) return;
        GlobalPosition at = aircraft.transform.position.ToGlobalPosition();
        int n = picture.CopyAirDefence(observer, rings);
        hasSam = true;
        for (int i = 0; i < n; i++)
            if (ObjectiveMath.Radar(rings[i]) && ObjectiveMath.Expose(rings[i], at.x, at.z, aircraft.radarAlt).Inside) samRings++;
    }

    public void Clear()
    {
        live = false;
        aircraft = null;
        stamp = -1;
    }
}
