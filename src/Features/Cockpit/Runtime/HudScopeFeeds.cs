using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Collects cargo, troops, paratroopers and gliders on board, plus bearing, distance and glide reach to the landing zone,
/// for the HUD's cargo display.
/// </summary>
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
        Vector3 velocity = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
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

/// <summary>
/// Renders the small seeker picture of your newest missile in flight for the bottom-right missile cam card, and holds the
/// last image briefly after it is gone.
/// </summary>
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

    public void Guidance(out float rangeM, out float closureMps, out float ttiS)
    {
        rangeM = closureMps = ttiS = float.NaN;
        Unit target = riding != null && !riding.disabled ? ShotBook.TargetOf(riding) : null;
        if (target == null) return;
        Vector3 los = target.transform.position - riding.transform.position;
        rangeM = los.magnitude;
        if (rangeM <= 1f) return;
        Vector3 own = riding.rb != null ? riding.rb.linearVelocity : Vector3.zero, theirs = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
        closureMps = -Vector3.Dot(theirs - own, los / rangeM);
        ttiS = BoscaliSummer.Features.Cockpit.Domain.ShotMath.TimeToGo(rangeM, closureMps);
    }

    public void Tick(IReadOnlyList<Missile> live, bool allowed, float now)
    {
        if (!allowed)
        {
            feed.Release();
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
            riding = null;
            if (Texture == null)
            {
                feed.Release();
                lostAt = -1f;
            }
            else if (lostAt < 0f)
            {
                feed.Idle();
                lostAt = now;
            }
            else if (now - lostAt > HoldSeconds)
            {
                feed.Release();
                Texture = null;
                lostAt = -1f;
            }
            else
            {
                feed.Idle();
            }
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

/// <summary>
/// Moves the player's whole view onto one of their missiles in flight, steps to the next or previous one, and returns to
/// the former view when it is gone.
/// </summary>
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
        // Never taken: leave whoever has the camera alone. A destroyed missile is not null here and still gives it back.
        if (exiting || ReferenceEquals(current, null)) return;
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
        GameAccess.TryGetLiveLocalAircraft(out Aircraft local, allowEjected: true) ? local : null;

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

        // Game 0.35+: the Switch View key calls this; the missile view ignored it before 0.35 too.
        public override void ChangeState(CameraStateManager cam) { }

        private void SnapPose(CameraStateManager cam)
        {
            Missile m = owner.current;
            if (m == null || m.disabled) return;
            Transform t = m.transform;
            cam.cameraPivot.SetPositionAndRotation(t.position + t.forward * (m.maxRadius + 0.5f), t.rotation);
            cam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            cam.cameraVelocity = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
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

/// <summary>
/// Remembers each missile and bomb you launched: seeker, first target, flight path, when an active radar missile went
/// pitbull, and whether it lost its target.
/// </summary>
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
        MissileSeeker s = m.seeker != null ? m.seeker : m.GetComponent<MissileSeeker>();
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

/// <summary>Builds the shot page's picture of your weapons in flight: positions, targets, time to impact, and recent hits and misses.</summary>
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
        Vector3 velocity = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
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
            Vector3 tv = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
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
        Vector3 v = u.rb != null ? u.rb.linearVelocity : Vector3.zero;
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

/// <summary>
/// Reads every weapon station for the HUD's stores strip: ammo, reload time, selected weapon, safety, salvo, in-range cue
/// and capacitor charge.
/// </summary>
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
        !safe && targets > 0 && combat != null && combat.weaponState is NuclearOption.PhysicalHUD.PhysicalHUDMissileState ms && ms.allRequirementsMet;

    private string NameOf(int index, WeaponStation s, WeaponInfo info)
    {
        if (!ReferenceEquals(namedFor[index], info) || namedCargo[index] != s.Cargo || names[index] == null)
        {
            namedFor[index] = info;
            namedCargo[index] = s.Cargo;
            icons[index] = StoreIcons.Id(info.weaponIcon);
            names[index] =(s.Cargo ? "Cargo (" + info.weaponName + ")" : info.weaponName ?? "").ToUpperInvariant();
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
        float kj = supply.GetChargeKJ(), max = PowerSupplyCompat.Capacity(supply);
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

/// <summary>
/// Gathers aircraft state for the HUD's systems page: damage, fuel, remaining arms, G-load, wind, turbulence, cloud, time
/// of day and ace heat.
/// </summary>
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
        cache.Arms = frame.Arms = Arms(aircraft);
        cache.Cm = frame.Cm;
        cache.CmCount = frame.CmCount;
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

    private static ArmsState Arms(Aircraft aircraft)
    {
        var arms = ArmsState.None;
        List<WeaponStation> list = aircraft.weaponStations;
        for (int i = 0; list != null && i < list.Count; i++)
        {
            WeaponStation s = list[i];
            WeaponInfo info = s != null ? s.WeaponInfo : null;
            if (info == null) continue;
            RoleIdentity use = info.effectiveness;
            // Cargo, jammers, boosters and tanks hit nothing, so they never keep the guns "loaded".
            bool kit = info.jammer || info.cargo || info.troops || info.sling || info.jato || info.mountedUnit
                || !info.energy && use.antiAir + use.antiSurface + use.antiMissile + use.antiRadar <= 0f;
            CargoStationRead.ReadAmmo(s, out int ammo, out int max);
            arms = HudCalls.Arms(arms, kit, info.energy, ammo, max, s.Reloading);
        }
        return arms;
    }
}

/// <summary>Builds the threat page (RWR) from inbound missiles and radars that see you, and counts the known radar SAM rings you are inside.</summary>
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

/// <summary>
/// Picks what the HUD's OBJECTIVE page shows: the selected secondary objective, else the first active one, else your side's
/// first active war contract, with time left and reward.
/// </summary>
internal sealed class ObjectiveScopeFeed
{
    private readonly AirDefenceRing[] rings = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
    private ObjectiveScope cache;
    private bool live;
    private int stamp = -1;
    private Aircraft aircraft;

    public void Update(Aircraft hud)
    {
        aircraft = hud;
        stamp = -1;
    }

    public void Clear()
    {
        live = false;
        aircraft = null;
        stamp = -1;
        cache = default;
    }

    public bool Read(out ObjectiveScope data)
    {
        if (stamp != Time.frameCount)
        {
            stamp = Time.frameCount;
            live = Build(out cache);
        }
        data = cache;
        return live;
    }

    private bool Build(out ObjectiveScope data)
    {
        data = default;
        Aircraft ac = aircraft;
        if ((ac == null || ac.disabled) && (!GameManager.GetLocalAircraft(out ac) || ac == null || ac.disabled)) return false;
        Vector3 ownG = ac.transform.position.ToGlobalPosition().AsVector3();
        float ownHeading = (ac.transform.eulerAngles.y % 360f + 360f) % 360f;
        float ownAgl = Mathf.Max(0f, ac.radarAlt);
        int ringCount = CopyRings(ac);

        if (SecondaryObjectivesState.Available)
        {
            SecondaryObjectiveView chosen = PickObjective();
            if (chosen != null)
            {
                float left = Mathf.Max(0f, chosen.SecondsRemaining);
                float total = chosen.SecondsRemaining > 0f && chosen.Progress < 0.99f
                    ? chosen.SecondsRemaining / Mathf.Max(0.05f, 1f - chosen.Progress)
                    : Mathf.Max(60f, left);
                ObjectiveTasking task = chosen.Tasking;
                ObjectivePhase[] phases = task != null ? task.Phases : null;
                int current = task != null && task.CurrentPhase >= 0 ? task.CurrentPhase : 0;

                data = new ObjectiveScope
                {
                    Id = chosen.Id,
                    Title = chosen.Title,
                    Target = chosen.Target,
                    Contact = task != null ? task.Contact : (chosen.HasMarker ? ObjectiveContact.Known : ObjectiveContact.Unavailable),
                    HasMarker = chosen.HasMarker,
                    X = chosen.X,
                    Z = chosen.Z,
                    Radius = chosen.Radius,
                    OwnX = ownG.x,
                    OwnZ = ownG.z,
                    OwnHeading = ownHeading,
                    OwnAgl = ownAgl,
                    Left = left,
                    Total = total,
                    Money = chosen.Money,
                    Xp = chosen.Xp,
                    Multiplier = 1f,
                    Phases = phases,
                    PhaseCount = phases != null ? phases.Length : 0,
                    Current = current,
                    NextAction = task != null ? task.NextAction : null,
                    Blocker = task != null ? task.Blocker : null,
                    RingCount = ringCount,
                    Rings = rings,
                };
                return true;
            }
        }

        if (WarState.Available)
        {
            byte side = WarState.LocalSide;
            IReadOnlyList<WarContractView> contracts = WarState.Contracts;
            for (int i = 0; contracts != null && i < contracts.Count; i++)
            {
                WarContractView c = contracts[i];
                if (c.Status != WarContractStatus.Active) continue;
                if (side != 0 && c.Side != side) continue;
                float cx = c.X, cz = c.Z;
                if (cx == 0f && cz == 0f && c.TargetZoneId > 0 && WarState.TryGetZone(c.TargetZoneId, out WarZoneView z))
                {
                    cx = z.X;
                    cz = z.Z;
                }
                float left = Mathf.Max(0f, c.ExpiresAt - WarState.GameTime);
                data = new ObjectiveScope
                {
                    Id = c.Id,
                    Title = c.Title,
                    Target = c.TargetName,
                    Contact = ObjectiveContact.Known,
                    HasMarker = cx != 0f || cz != 0f,
                    X = cx,
                    Z = cz,
                    Radius = c.RadiusM,
                    OwnX = ownG.x,
                    OwnZ = ownG.z,
                    OwnHeading = ownHeading,
                    OwnAgl = ownAgl,
                    Left = left,
                    Total = Mathf.Max(60f, left),
                    Money = c.Money,
                    Xp = c.Xp,
                    Multiplier = 1f,
                    NextAction = c.Detail,
                    RingCount = ringCount,
                    Rings = rings,
                };
                return true;
            }
        }

        return false;
    }

    private int CopyRings(Aircraft ac)
    {
        ThreatPictureService picture = ThreatPictureService.Active;
        FactionHQ hq = ac.NetworkHQ;
        if (picture == null || hq == null) return 0;
        int observer = hq.GetInstanceID();
        return picture.IsReady(observer) ? picture.CopyAirDefence(observer, rings) : 0;
    }

    private static SecondaryObjectiveView PickObjective()
    {
        IReadOnlyList<SecondaryObjectiveView> list = SecondaryObjectivesState.Objectives;
        if (list == null || list.Count == 0) return null;
        int selectedId = SecondaryObjectivesState.SelectedForHud;
        SecondaryObjectiveView fallback = null;
        for (int i = 0; i < list.Count; i++)
        {
            SecondaryObjectiveView item = list[i];
            if (item == null || !item.IsActive || item.IsComplete) continue;
            if (selectedId > 0 && item.Id == selectedId) return item;
            fallback ??= item;
        }
        return fallback;
    }
}

/// <summary>
/// Lists your side's running support for the HUD's strike page: artillery, tungsten rod, satellite, cyber and special
/// forces, with countdowns and cooldowns.
/// </summary>
internal sealed class StrikeScopeFeed
{
    private readonly StrikeTrack[] tracks = new StrikeTrack[6];
    private readonly PerkTile[] perks = new PerkTile[8];
    private StrikeScope cache;
    private bool live;
    private int stamp = -1;
    private Aircraft aircraft;

    public void Update(Aircraft hud)
    {
        aircraft = hud;
        stamp = -1;
    }

    public void Clear()
    {
        live = false;
        aircraft = null;
        stamp = -1;
        cache = default;
    }

    public bool Read(out StrikeScope data)
    {
        if (stamp != Time.frameCount)
        {
            stamp = Time.frameCount;
            live = Build(out cache);
        }
        data = cache;
        return live;
    }

    private static readonly System.Collections.Generic.Dictionary<int, string> SiteKindUpper =
        new System.Collections.Generic.Dictionary<int, string>(16);

    private static string SiteKindUpperLabel(WarOpsSiteKind kind)
    {
        int key = (int)kind;
        if (!SiteKindUpper.TryGetValue(key, out string label))
        {
            if (SiteKindUpper.Count >= 64) SiteKindUpper.Clear();
            label = kind.ToString().ToUpperInvariant();
            SiteKindUpper[key] = label;
        }
        return label;
    }

    private bool Build(out StrikeScope data)
    {
        data = default;
        if (!WarState.Available) return false;
        byte side = WarState.LocalSide;
        if (side == 0) return false;
        Aircraft ac = aircraft;
        if ((ac == null || ac.disabled) && (!GameManager.GetLocalAircraft(out ac) || ac == null || ac.disabled)) return false;

        Vector3 ownG = ac.transform.position.ToGlobalPosition().AsVector3();
        float now = WarState.GameTime;
        IReadOnlyList<WarOpsSiteView> sites = WarState.OpsSites;
        int trackCount = 0, perkCount = 0, cyberRow = -1;
        bool satOpen = false, satCamera = false, hasSof = false;
        float satLeft = 0f, satTotal = 1f, sofLeft = 0f, sofTotal = 1f;
        string sofMission = null;
        var cyber = new StrikeScope();

        for (int i = 0; sites != null && i < sites.Count; i++)
        {
            WarOpsSiteView s = sites[i];
            bool active = s.ActiveUntil > now;
            if (s.Side != side || !s.Alive && !active) continue;
            bool drawn = false; // the page has its own picture of it
            float left = Mathf.Max(0f, s.ActiveUntil - now);
            float dur = Mathf.Max(1f, s.ActiveUntil - s.ActiveFrom);
            bool cooling = !active && s.CooldownUntil > now;
            float coolLeft = Mathf.Max(0f, s.CooldownUntil - now);
            // The effect starts when the round lands, the jammer is in place or the team is down.
            float eta = s.EffectAt - now, effect = Mathf.Max(0f, s.ActiveUntil - s.EffectAt);
            float dx = s.TargetX - ownG.x, dz = s.TargetZ - ownG.z;
            float range = Mathf.Sqrt(dx * dx + dz * dz);
            float brg = (Mathf.Atan2(dx, dz) * Mathf.Rad2Deg + 360f) % 360f;

            if (active && s.Family == WarOpsFamily.Space &&
                (s.ActiveAction == WarOpsActionId.ReconPass || s.ActiveAction == WarOpsActionId.MoverTracking))
            {
                satOpen = drawn = true;
                satCamera = s.ActiveAction == WarOpsActionId.ReconPass;
                satLeft = left;
                satTotal = dur;
            }
            // Two at once: the one the pilot is nearer to is the one that covers them.
            if (active && s.Family == WarOpsFamily.Cyber && (!cyber.CyberLive || range < cyber.CyberRangeM))
            {
                cyber.CyberLive = true;
                cyberRow = perkCount;
                cyber.CyberName = s.ActiveActionLabel;
                cyber.CyberEta = eta;
                cyber.CyberLeft = eta > 0f ? eta : left;
                cyber.CyberTotal = eta > 0f ? s.EffectAt - s.ActiveFrom : effect;
                cyber.CyberRadiusM = s.TargetRadiusM;
                cyber.CyberRangeM = range;
                cyber.CyberBearingDeg = brg;
            }
            if (active && s.Family == WarOpsFamily.Sof)
            {
                hasSof = true;
                sofLeft = eta > 0f ? eta : left;
                sofTotal = eta > 0f ? s.EffectAt - s.ActiveFrom : effect;
                sofMission = eta > 0f ? "INBOUND" : s.ActiveActionLabel;
            }
            if (active && (s.Family == WarOpsFamily.Fires || s.ActiveAction == WarOpsActionId.TungstenRod) && trackCount < tracks.Length)
            {
                drawn = trackCount < StrikeMath.MaxTracks;
                StrikeKind kind = s.ActiveAction switch
                {
                    WarOpsActionId.TungstenRod => StrikeKind.Rod,
                    WarOpsActionId.SmokeEmp => StrikeKind.Emp,
                    WarOpsActionId.PrecisionStrike => StrikeKind.Precision,
                    _ => StrikeKind.Barrage,
                };
                tracks[trackCount++] = new StrikeTrack
                {
                    Id = s.Id,
                    Kind = kind,
                    Eta = eta,
                    Linger = effect,
                    Lead = s.Stage == 1 && kind != StrikeKind.Rod ? 0f : s.EffectAt - s.ActiveFrom,
                    RangeM = range,
                    BearingDeg = brg,
                    Target = s.TargetUnit != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = s.TargetUnit }, out Unit marked) && marked != null
                        ? marked.unitName : null,
                };
            }
            if ((active && !drawn || cooling) && perkCount < perks.Length)
            {
                PerkFront front = s.Family == WarOpsFamily.Space ? PerkFront.Space
                    : s.Family == WarOpsFamily.Cyber ? PerkFront.Cyber
                    : s.Family == WarOpsFamily.Fires ? PerkFront.Fires
                    : PerkFront.Sof;
                perks[perkCount++] = new PerkTile
                {
                    Name = !string.IsNullOrEmpty(s.ActiveActionLabel) ? s.ActiveActionLabel : SiteKindUpperLabel(s.Kind),
                    Front = front,
                    State = active ? PerkPhase.Armed : PerkPhase.Cooling,
                    Cooldown = active ? left : coolLeft,
                    Total = active ? dur : Mathf.Max(30f, coolLeft),
                };
            }
        }

        // The cyber pane already shows the nearest one; any other keeps its line.
        if (cyberRow >= 0 && cyberRow < perkCount) Array.Copy(perks, cyberRow + 1, perks, cyberRow, --perkCount - cyberRow);

        if (trackCount == 0 && perkCount == 0 && !satOpen && !cyber.CyberLive && !hasSof) return false;

        data = cyber;
        data.TrackCount = trackCount;
        data.Tracks = tracks;
        data.PerkCount = perkCount;
        data.Perks = perks;
        data.SatOpen = satOpen;
        data.SatCamera = satCamera;
        data.SatLeft = satLeft;
        data.SatTotal = satTotal;
        data.HasSof = hasSof;
        data.SofLeft = sofLeft;
        data.SofTotal = sofTotal;
        data.SofName = hasSof ? "SOF" : null;
        data.SofMission = sofMission;
        return true;
    }
}
