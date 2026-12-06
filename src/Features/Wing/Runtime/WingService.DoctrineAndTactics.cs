using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

internal sealed partial class WingService
{
    public static float FireAccuracyMetres = 100f, BeamRangeMetres = 60000f;
    private const float NativeFireGap = 2.5f, HoldRecheck = 0.5f;

    public WingDoctrine Doctrine { get; private set; } = WingDoctrine.Reserve;
    public int StandingShots { get; private set; }
    public int SplashShots { get; private set; }

    private readonly Unit[] standingOthers = new Unit[FormationCatalog.MaxSlots];
    private readonly List<WeaponStation> standingStations = new List<WeaponStation>();
    private static readonly Dictionary<WeaponInfo, bool> sarh = new Dictionary<WeaponInfo, bool>();
    private static readonly Dictionary<WeaponInfo, StoreClass> storeClass = new Dictionary<WeaponInfo, StoreClass>();
    private readonly Vec3[] splitSum = new Vec3[ElementRoster.MaxElements];
    private readonly int[] splitCount = new int[ElementRoster.MaxElements];
    private static readonly List<Aircraft> mates = new List<Aircraft>(FormationCatalog.MaxSlots);
    private readonly Vec3[] friendPos = new Vec3[FormationCatalog.MaxSlots + 1], friendFwd = new Vec3[FormationCatalog.MaxSlots + 1];

    private void LoadDoctrine()
    {
        string text = WingSettings.Instance != null ? WingSettings.Instance.Doctrine.Value : "";
        if (!WingDoctrine.TryParse(text, out WingDoctrine d))
        {
            if (!string.IsNullOrWhiteSpace(text)) WingLog.Logger?.LogWarning($"[Wing] doctrine '{text}' not understood; using RESERVE");
            d = WingDoctrine.Reserve;
        }
        Doctrine = d;
    }

    public void SetDoctrine(WingDoctrine d, int element)
    {
        if (element <= 0) { SetDoctrine(d); return; }
        Settings.SetDoctrine(element, d);
        WingLog.Logger?.LogInfo($"[Wing] element {ElementRoster.Letter(element)} doctrine {d.PatternName}");
    }

    public WingDoctrine DoctrineOf(int e) => Settings.DoctrineOf(e, Doctrine);
    public WingDoctrine DoctrineFor(WingMember m) => DoctrineFor(m, DoctrineOf(ElementOf(m)));
    public WingDoctrine DoctrineFor(WingMember m, WingDoctrine element) =>
        Settings.Members.Resolve(m.Aircraft != null ? m.Aircraft.persistentID.Id : 0u, element);
    public bool KeepsOwn(WingMember m, DoctrineAxis axis) => m.Aircraft != null && Settings.Members.Has(m.Aircraft.persistentID.Id, axis);
    public bool KeepsOwn(WingMember m) => m.Aircraft != null && Settings.Members.Has(m.Aircraft.persistentID.Id);
    public bool ClearMemberDoctrine(WingMember m) => m.Aircraft != null && Settings.Members.Forget(m.Aircraft.persistentID.Id);

    public void CarrySettings(int from, int to)
    {
        Settings.Copy(from, to);
        wings[to]?.SetFormation(ShapeOf(to), Selection.SpacingMetres);
    }

    public void SetAxis(int element, DoctrineAxis axis, byte value)
    {
        if (element > 0)
        {
            Settings.SetDoctrine(element, DoctrineOf(element).With(axis, value));
            WingLog.Logger?.LogInfo($"[Wing] element {ElementRoster.Letter(element)} {axis} {value}");
            return;
        }
        for (int e = 1; e < ElementRoster.MaxElements; e++)
        {
            if (!Roster.InUse(e)) continue;
            if (Settings.HasDoctrine(e)) { if (element < 0) Settings.SetDoctrine(e, DoctrineOf(e).With(axis, value)); }
            else if (element == 0) Settings.SetDoctrine(e, Doctrine);
        }
        SetDoctrine(Doctrine.With(axis, value));
    }

    public void SetProfile(int element, WingDoctrine d)
    {
        if (element > 0) { SetDoctrine(d, element); return; }
        for (int e = 1; e < ElementRoster.MaxElements; e++)
        {
            if (!Roster.InUse(e)) continue;
            if (Settings.HasDoctrine(e)) { if (element < 0) Settings.SetDoctrine(e, d); }
            else if (element == 0) Settings.SetDoctrine(e, Doctrine);
        }
        SetDoctrine(d);
    }

    public bool SetMemberAxis(WingMember m, DoctrineAxis axis, byte value) =>
        m.Aircraft != null && Settings.Members.SetOverride(m.Aircraft.persistentID.Id, axis, value);

    public bool SetMemberDoctrine(WingMember m, WingDoctrine d) =>
        m.Aircraft != null && Settings.Members.SetBase(m.Aircraft.persistentID.Id, d);

    public void SetDoctrine(WingDoctrine d)
    {
        Doctrine = d;
        if (WingSettings.Instance != null) WingSettings.Instance.Doctrine.Value = d.ToString();
        WingLog.Logger?.LogInfo($"[Wing] doctrine {d.PatternName} ({d})");
    }

    private static bool HoldsFormation(BehaviourId b) =>
        b == BehaviourId.StationKeep || b == BehaviourId.Rejoin || b == BehaviourId.HoldOverhead || b == BehaviourId.Trail;

    private void FireFromSlot(WingMember m, float dt)
    {
        if (!m.Cadence.Due(dt, m.Perks.IntervalScale)) return;
        m.StandingTarget = null;
        if (m.Engaged || m.Recovery != null || m.OnGround || m.Released || !HoldsFormation(m.Brain.Mind.Current)) return;
        WingDoctrine doctrine = DoctrineFor(m);
        StandingMode mode = StandingFire.Decide(doctrine.Targets, out DoctrineAllow allow);
        if (mode == StandingMode.None) return;
        Aircraft a = m.Aircraft;
        FactionHQ hq = a != null ? a.NetworkHQ : null;
        if (hq == null || hq.trackingDatabase == null || a.weaponStations == null || a.weaponManager == null) return;
        float range = WingDoctrineRules.EngageRange(doctrine.Reach) * m.Perks.ReachScale;
        AnchorSample anchor = AnchorOf(ElementOf(m));
        Vec3 cover = anchor.Present ? anchor.Pos : a.GlobalPosition().ToVec3();
        int others = 0;
        foreach (WingMember o in Members)
        {
            if (ReferenceEquals(o, m) || others >= standingOthers.Length) continue;
            Unit taken = o.Engaged ? NativeTarget(o) : o.StandingTarget;
            if (taken != null) standingOthers[others++] = taken;
        }
        standingStations.Clear();
        foreach (WeaponStation w in a.weaponStations)
            if (UsableBy(m, doctrine, w) && w.WeaponInfo.missile && !w.WeaponInfo.gun && !w.WeaponInfo.bomb) standingStations.Add(w);
        if (standingStations.Count == 0) { for (int i = 0; i < others; i++) standingOthers[i] = null; return; }

        GlobalPosition at = a.GlobalPosition();
        Vector3 nose = a.transform.forward;
        Unit best = null;
        WeaponStation bestStation = null;
        float bestScore = 0f;
        foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
        {
            TrackingInfo t = pair.Value;
            if (t == null || !t.TryGetUnit(out Unit u) || u == null || u.disabled || u is Missile || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
            bool air = u.definition != null && u.definition.typeIdentity.air > 0.5f;
            float fromCover = mode == StandingMode.Cover ? (t.GetPosition().ToVec3() - cover).Length : 0f;
            if (mode == StandingMode.Cover ? !(u is Aircraft) || fromCover > range : !StandingFire.Allows(allow, air)) continue;
            if (!WeaponsFilter.AllowsTarget(doctrine.Weapons, air)) continue;
            Vector3 to = t.GetPosition() - at;
            float distance = to.magnitude;
            if (distance > range || !hq.IsTargetPositionAccurate(u, FireAccuracyMetres)) continue;
            float off = Vector3.Angle(nose, to);
            int committed = 0;
            for (int i = 0; i < others; i++) if (ReferenceEquals(standingOthers[i], u)) committed++;
            foreach (WeaponStation w in standingStations)
            {
                TargetRequirements req = w.WeaponInfo.targetRequirements;
                float maxRange = PerkRange(m, w, a, u, to);
                if (!StandingFire.InEnvelope(distance, req.minRange, maxRange, u.radarAlt, req.minAltitude, req.maxAltitude, off, m.Perks.Boresight(req.minAlignment), a.speed, req.minOwnerSpeed)) continue;
                if (StandingFire.Saturated(committed, t.missileAttacks, w.WeaponInfo.CalcAttacksNeeded(u))) continue;
                OpportunityThreat ot = CombatAI.AnalyzeTarget(w, a, t, 0f, distance, maxRange / Mathf.Max(req.maxRange, 1f));
                if (ot.opportunity <= 0f) continue;
                int capacity = TargetSpread.Capacity(w.WeaponInfo.CalcAttacksNeeded(u));
                float score = mode == StandingMode.Cover
                    ? 1f / Math.Max(fromCover, 1f) / (1f + committed)
                    : TargetSpread.Score(ot.opportunity, ot.threat, distance, req.maxRange, committed, false, capacity);
                if (score <= bestScore) continue;
                if (!w.WeaponInfo.overHorizon && !u.LineOfSight(a.transform.position - Vector3.up * a.definition.spawnOffset.y, 1000f)) continue;
                bestScore = score; best = u; bestStation = w;
            }
        }
        for (int i = 0; i < others; i++) standingOthers[i] = null;
        if (best == null) return;
        bool launched = FireAt(m, bestStation, best, out bool attempted);
        if (attempted) m.Cadence.Fired();
        if (!launched) return;
        StandingShots++;
        WingLog.Verbose($"[Wing] #{m.Number} fox on {best.unitName} ({doctrine.PatternName})");
        CallFox(m, bestStation, best);
    }

    public int Splash(Unit target, out int capable, Func<WingMember, bool> who = null)
    {
        capable = 0;
        if (target == null || target.disabled) return 0;
        int fired = 0;
        foreach (WingMember m in Members)
        {
            if (!m.Sendable || m.Engaged || (who != null && !who(m))) continue;
            Aircraft a = m.Aircraft;
            FactionHQ hq = a.NetworkHQ;
            if (a.weaponStations == null || a.weaponManager == null || hq == null || hq.trackingDatabase == null) continue;
            WingDoctrine doctrine = DoctrineFor(m);
            if (!WeaponsFilter.AllowsTarget(doctrine.Weapons, IsAir(target))) continue;
            if (!hq.trackingDatabase.TryGetValue(target.persistentID, out TrackingInfo t) || t == null ||
                !hq.IsTargetPositionAccurate(target, FireAccuracyMetres)) continue;
            Vector3 to = t.GetPosition() - a.GlobalPosition();
            float distance = to.magnitude, off = Vector3.Angle(a.transform.forward, to);
            bool inEnvelope = false;
            int shots = 0;
            foreach (WeaponStation w in a.weaponStations)
            {
                if (!UsableBy(m, doctrine, w) || !w.WeaponInfo.missile || w.WeaponInfo.gun || w.WeaponInfo.bomb) continue;
                TargetRequirements req = w.WeaponInfo.targetRequirements;
                float maxRange = PerkRange(m, w, a, target, to);
                if (!StandingFire.InEnvelope(distance, req.minRange, maxRange, target.radarAlt, req.minAltitude, req.maxAltitude, off, m.Perks.Boresight(req.minAlignment), a.speed, req.minOwnerSpeed)) continue;
                if (CombatAI.AnalyzeTarget(w, a, t, 0f, distance, maxRange / Mathf.Max(req.maxRange, 1f)).opportunity <= 0f) continue;
                if (!w.WeaponInfo.overHorizon && !target.LineOfSight(a.transform.position - Vector3.up * a.definition.spawnOffset.y, 1000f)) continue;
                inEnvelope = true;
                bool launched = FireAt(m, w, target, out bool attempted);
                if (attempted) m.Cadence.Fired();
                if (launched)
                {
                    fired++; shots++;
                    WingLog.Verbose($"[Wing] #{m.Number} splash on {target.unitName}");
                    CallFox(m, w, target);
                }
                if (attempted && (!launched || shots >= m.Perks.SplashShots)) break;
            }
            if (inEnvelope) capable++;
        }
        SplashShots += fired;
        return fired;
    }

    private static float PerkRange(WingMember m, WeaponStation w, Aircraft a, Unit target, Vector3 to)
    {
        TargetRequirements req = w.WeaponInfo.targetRequirements;
        Vector3 targetVel = target.rb != null ? target.rb.velocity : Vector3.zero;
        Vector3 rel = targetVel - (a.rb != null ? a.rb.velocity : Vector3.zero);
        float d = Math.Max(to.magnitude, 1f);
        float closing = -Vector3.Dot(rel, to / d);
        float aspect = targetVel.sqrMagnitude > 1f ? Vector3.Angle(targetVel, -to) : 180f;
        bool radar = target is Aircraft && req.minIR <= 0f;
        return m.Perks.MaxRange(req.maxRange, radar, a.GlobalPosition().y, closing, aspect);
    }

    private static void CallFox(WingMember m, WeaponStation w, Unit target)
    {
        WingChatter radio = WingChatter.Instance;
        if (radio == null) return;
        TargetRequirements req = w.WeaponInfo.targetRequirements;
        string type = target.definition != null ? target.definition.unitName : target.unitName;
        radio.Shot(m, target is Aircraft, req.minIR > 0f, req.minRadar > 0f, type);
    }

    private static bool FireAt(WingMember m, WeaponStation station, Unit target, out bool attempted)
    {
        attempted = false;
        WeaponManager wm = m.Aircraft.weaponManager;
        if (m.Pilot == null || !station.Ready() || station.SalvoInProgress || station.SafetyIsOn(m.Aircraft)) return false;
        if (wm.currentWeaponStation != null && wm.currentWeaponStation.SalvoInProgress) return false;
        wm.currentWeaponStation = station;
        wm.ClearTargetList();
        wm.AddTargetList(target);
        m.Pilot.SetPrimaryTarget(target);
        int before = station.Ammo;
        attempted = true;
        m.Pilot.Fire();
        if (station.Ammo >= before) return false;
        m.StandingTarget = target;
        return true;
    }

    private void DisciplineRadars(float dt)
    {
        foreach (WingMember m in Members)
        {
            if (m.Released || !m.Alive) continue;
            Aircraft a = m.Aircraft;
            if (!a.IsServer || !(a.radar is Radar r) || r == null) continue;
            bool want = RadarDiscipline.Wanted(DoctrineFor(m).Radar, m.Engaged);
            if (!RadarDiscipline.Step(ref m.RadarGate, true, r.activated, want, dt)) continue;
            a.UserCode_CmdToggleRadar_1821461427();
            r.activated = want;
        }
    }

    private static void RestoreRadar(WingMember m)
    {
        Aircraft a = m.Aircraft;
        if (a == null || a.disabled || a.HasEjected() || !a.IsServer || !(a.radar is Radar r) || r == null || r.activated) return;
        a.UserCode_CmdToggleRadar_1821461427();
        r.activated = true;
    }

    internal static bool UsableBy(WingMember m, in WingDoctrine d, WeaponStation w) => Usable(m.Aircraft, w) && Allowed(d, m.Engaged, w);

    private static bool Allowed(in WingDoctrine d, bool engaged, WeaponStation w)
    {
        if (w == null || w.WeaponInfo == null) return false;
        WeaponInfo i = w.WeaponInfo;
        return WeaponsFilter.AllowsStation(d.Weapons, StoreOf(i), Sarh(i), RadarDiscipline.Wanted(d.Radar, engaged));
    }

    private static StoreClass StoreOf(WeaponInfo i)
    {
        if (i == null) return StoreClass.Other;
        if (!storeClass.TryGetValue(i, out StoreClass c))
            storeClass[i] = c = StoreClasses.Of(i.gun, i.jammer, i.missile, i.bomb || i.glideBomb, i.effectiveness.antiAir, i.effectiveness.antiSurface);
        return c;
    }

    private static bool Sarh(WeaponInfo i)
    {
        if (sarh.TryGetValue(i, out bool known)) return known;
        bool s = i.weaponPrefab != null && i.weaponPrefab.GetComponent<SARHSeeker>() != null;
        sarh[i] = s;
        return s;
    }

    internal static bool IsAir(Unit u) => u is Missile || (u != null && u.definition != null && u.definition.typeIdentity.air > 0.5f);
    internal bool AllowsTarget(WingMember m, Unit u) => u == null || WeaponsFilter.AllowsTarget(DoctrineFor(m).Weapons, IsAir(u));

    internal bool FilterStations(Aircraft a, List<WeaponStation> stations, List<WeaponStation> into)
    {
        WingMember m = MemberOf(a);
        if (m == null || m.Released || stations == null) return false;
        WingDoctrine d = DoctrineFor(m);
        if (!WeaponsFilter.Restricts(d.Weapons, RadarDiscipline.Wanted(d.Radar, m.Engaged))) return false;
        into.Clear();
        for (int i = 0; i < stations.Count; i++) if (Allowed(d, m.Engaged, stations[i])) into.Add(stations[i]);
        return true;
    }

    internal void Veto(Aircraft a, ref CombatAI.TargetSearchResults result)
    {
        if (result.target == null) return;
        WingMember m = MemberOf(a);
        if (m != null && !AllowsTarget(m, result.target)) result = new CombatAI.TargetSearchResults(null, null, 0f, result.outOfAmmo);
    }

    public void Rechoose(Func<WingMember, bool> who)
    {
        foreach (WingMember m in Members)
        {
            if (!m.Engaged || m.Released || !m.Alive || (who != null && !who(m))) continue;
            PilotBaseState state = m.Pilot.currentState;
            if (state is AIPilotCombatModes plane) GameAccess.SetAiCurrentTarget(plane, null);
            else if (state is AIHeloCombatState helo) GameAccess.SetAiHeloCurrentTarget(helo, null);
            if (m.Aircraft.weaponManager != null) m.Aircraft.weaponManager.ClearTargetList();
            if (m.AssignedTarget != null && !AllowsTarget(m, m.AssignedTarget)) Assign(m, null);
        }
    }

    public int React(ReactionKind kind, Func<WingMember, bool> who, out string refusal)
    {
        refusal = null;
        for (int e = 0; e < splitSum.Length; e++) { splitSum[e] = Vec3.Zero; splitCount[e] = 0; }
        foreach (WingMember m in Members)
            if (InScope(m, who) && CannotReact(m) == null)
            { int e = ElementOf(m); splitSum[e] += m.Last.Pos; splitCount[e]++; }
        int started = 0;
        foreach (WingMember m in Members)
        {
            if (!InScope(m, who)) continue;
            string why = CannotReact(m);
            if (why == null)
            {
                var o = new ReactionOrder { Kind = kind };
                if (kind == ReactionKind.Split)
                {
                    int e = ElementOf(m);
                    LeaderEstimate lead = WingOf(e).Frame.Leader;
                    Vec3 centroid = splitCount[e] > 0 ? splitSum[e] * (1f / splitCount[e]) : m.Last.Pos;
                    o.Side = ReactionManeuver.SplitSide(m.Last.Pos, centroid, splitCount[e] >= 2, lead.Pos, lead.Track, m.Seat);
                }
                else if (kind == ReactionKind.Beam && NearestAirThreat(m.Aircraft, out Vec3 threat, out _, out _) &&
                         (threat - m.Last.Pos).Length <= BeamRangeMetres)
                { o.HasThreat = true; o.Threat = threat; }
                why = m.Brain.React(o, m.Last, m.Last.RadarAlt, m.Profile, missionTime, Events);
            }
            if (why == null) started++;
            else refusal = (refusal == null ? "" : refusal + ", ") + "#" + m.Number + " " + why;
        }
        if (started == 0 && refusal == null) refusal = "nobody in scope";
        return started;
    }

    private static bool InScope(WingMember m, Func<WingMember, bool> who) => !m.Released && m.Alive && (who == null || who(m));

    private static string CannotReact(WingMember m)
    {
        if (m.OnGround) return "on the ground";
        if (m.Settle != null) return "landed";
        if (m.Recovery != null) return "going home";
        if (m.Engaged) return "fighting";
        if (!ReferenceEquals(m.Pilot.currentState, m.State)) return "not in formation";
        return null;
    }

    private static bool Team(AIPilotCombatModes ai, Unit target, bool wantMates)
    {
        mates.Clear();
        Aircraft a = ai.aircraft;
        WingService wing = Instance;
        WingMember m = wing != null ? wing.MemberOf(a) : null;
        if (m == null) return WingSquad.Hunters(a, target, wantMates ? mates : null);
        if (!m.Engaged) return false;
        if (wantMates)
            foreach (WingMember o in wing.Members)
                if (!ReferenceEquals(o, m) && o.Engaged && o.Alive && ReferenceEquals(NativeTarget(o), target)) mates.Add(o.Aircraft);
        return true;
    }

    public static void HoldLongShot(AIPilotCombatModes ai)
    {
        float now = Time.timeSinceLevelLoad;
        if (now - ai.lastFiredTime <= NativeFireGap || ai.currentWeaponInfo == null) return;
        if (!(ai.currentTarget is Aircraft target) || target == null || !Team(ai, target, false)) return;
        Vec3 vel = target.rb != null ? target.rb.velocity.ToVec3() : Vec3.Zero;
        float aspect = AirTactics.AspectDeg(ai.targetVector.ToVec3(), vel);
        if (ai.targetDist <= AirTactics.ShotRange(ai.currentWeaponInfo.targetRequirements.maxRange, aspect)) return;
        ai.lastFiredTime = now - NativeFireGap + HoldRecheck;
    }

    public static void FlyOffNose(AIPilotCombatModes ai)
    {
        if (ai.attackMode != AIPilotCombatModes.AttackMode.FlyingToTarget || ai.currentTargetTracking == null) return;
        if (!(ai.currentTarget is Aircraft target) || target == null || !Team(ai, target, true)) return;
        Aircraft a = ai.aircraft;
        Vec3 vel = target.rb != null ? target.rb.velocity.ToVec3() : Vec3.Zero;
        GlobalPosition own = a.GlobalPosition();
        bool paired = false;
        float otherAspect = float.MaxValue;
        Vec3 fromOther = default;
        foreach (Aircraft o in mates)
        {
            GlobalPosition at = o.GlobalPosition();
            Vec3 toBandit = (ai.targetKnownPosition - at).ToVec3();
            if (toBandit.SqrLength > AirTactics.SupportRange * AirTactics.SupportRange) continue;
            float aspect = AirTactics.AspectDeg(toBandit, vel);
            if (aspect >= otherAspect) continue;
            paired = true; otherAspect = aspect; fromOther = (own - at).ToVec3();
        }
        float mine = AirTactics.AspectDeg(ai.targetVector.ToVec3(), vel);
        float deg = AirTactics.OffsetDeg(ai.targetDist, mine, ai.currentTargetTracking.missileAttacks > 0, paired,
            paired ? AirTactics.Role(mine, otherAspect) : 0);
        if (deg <= 0f) return;
        Vec3 line = (ai.destination - own).ToVec3();
        Vec3 off = AirTactics.OffsetToward(line, deg, paired ? fromOther : a.transform.forward.ToVec3());
        ai.destination = own + off.ToUnity();
    }

    public static void LastDitch(AIPilotCombatModes ai, ref GlobalPosition evadeDestination)
    {
        if (ai.evadeMode != AIPilotCombatModes.EvadeMode.IR || ai.missileAlerts.Count == 0) return;
        Missile x = ai.missileAlerts[0];
        Aircraft a = ai.aircraft;
        if (x == null || x.rb == null || a.rb == null) return;
        GlobalPosition own = a.GlobalPosition();
        Vec3 los = (own - x.GlobalPosition()).ToVec3(), vel = a.rb.velocity.ToVec3();
        if (!AirTactics.BreakNow(los, x.rb.velocity.ToVec3() - vel) || !Team(ai, ai.currentTarget, false)) return;
        evadeDestination = own + ((AirTactics.Beam(los, vel) + Vec3.Up * AirTactics.BreakClimb) * AirTactics.BreakDistance).ToUnity();
        ai.aimEffort = 1f;
    }

    private int Friends(WingMember self)
    {
        int n = 0;
        Aircraft p = Player;
        if (p != null) { friendPos[n] = p.GlobalPosition().ToVec3(); friendFwd[n++] = p.transform.forward.ToVec3(); }
        foreach (WingMember o in Members)
        {
            if (ReferenceEquals(o, self) || o.Released || !o.Alive || o.OnGround || n >= friendPos.Length) continue;
            friendPos[n] = o.Aircraft.GlobalPosition().ToVec3();
            friendFwd[n++] = o.Aircraft.transform.forward.ToVec3();
        }
        return n;
    }

    private bool MenacesFriend(Aircraft hostile, Vec3 at, int friends)
    {
        Vec3 fwd = hostile.transform.forward.ToVec3();
        for (int i = 0; i < friends; i++) if (AirTactics.Menaces(at - friendPos[i], friendFwd[i], fwd)) return true;
        return false;
    }
}
