using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime.Chatter;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        public WingDoctrine Doctrine { get; private set; } = WingDoctrine.Reserve;

        public int StandingShots { get; private set; }

        private readonly Unit[] standingOthers = new Unit[FormationCatalog.MaxSlots];
        private readonly List<WeaponStation> standingStations = new List<WeaponStation>();

        public static float FireAccuracyMetres = 100f;

        private void LoadDoctrine()
        {
            string text = WingSettings.Instance != null ? WingSettings.Instance.Doctrine.Value : "";
            if (!WingDoctrine.TryParse(text, out WingDoctrine d))
            {
                if (!string.IsNullOrWhiteSpace(text)) WingLog.Logger.LogWarning($"[Wing] doctrine '{text}' not understood; using RESERVE");
                d = WingDoctrine.Reserve;
            }
            Doctrine = d;
        }

        public void SetDoctrine(WingDoctrine d, int element)
        {
            if (element <= 0)
            {
                SetDoctrine(d);
                return;
            }
            Settings.SetDoctrine(element, d);
            WingLog.Logger.LogInfo($"[Wing] element {ElementRoster.Letter(element)} doctrine {d.PatternName}");
        }

        public WingDoctrine DoctrineOf(int e) => Settings.DoctrineOf(e, Doctrine);

        public WingDoctrine DoctrineFor(WingMember m) => DoctrineFor(m, DoctrineOf(ElementOf(m)));

        public WingDoctrine DoctrineFor(WingMember m, WingDoctrine element) =>
            Settings.Members.Resolve((object)m.Aircraft != null ? m.Aircraft.persistentID.Id : 0u, element);

        public bool KeepsOwn(WingMember m, DoctrineAxis axis) =>
            (object)m.Aircraft != null && Settings.Members.Has(m.Aircraft.persistentID.Id, axis);

        public bool KeepsOwn(WingMember m) => (object)m.Aircraft != null && Settings.Members.Has(m.Aircraft.persistentID.Id);

        public bool ClearMemberDoctrine(WingMember m) => (object)m.Aircraft != null && Settings.Members.Forget(m.Aircraft.persistentID.Id);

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
                WingLog.Logger.LogInfo($"[Wing] element {ElementRoster.Letter(element)} {axis} {value}");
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
            if (element > 0)
            {
                SetDoctrine(d, element);
                return;
            }
            for (int e = 1; e < ElementRoster.MaxElements; e++)
            {
                if (!Roster.InUse(e)) continue;
                if (Settings.HasDoctrine(e)) { if (element < 0) Settings.SetDoctrine(e, d); }
                else if (element == 0) Settings.SetDoctrine(e, Doctrine);
            }
            SetDoctrine(d);
        }

        public bool SetMemberAxis(WingMember m, DoctrineAxis axis, byte value) =>
            (object)m.Aircraft != null && Settings.Members.SetOverride(m.Aircraft.persistentID.Id, axis, value);

        public bool SetMemberDoctrine(WingMember m, WingDoctrine d) =>
            (object)m.Aircraft != null && Settings.Members.SetBase(m.Aircraft.persistentID.Id, d);

        public void SetDoctrine(WingDoctrine d)
        {
            Doctrine = d;

            if (WingSettings.Instance != null) WingSettings.Instance.Doctrine.Value = d.ToString();
            WingLog.Logger.LogInfo($"[Wing] doctrine {d.PatternName} ({d})");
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
            if (standingStations.Count == 0)
            {
                for (int i = 0; i < others; i++) standingOthers[i] = null;
                return;
            }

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
                for (int i = 0; i < others; i++)
                    if (ReferenceEquals(standingOthers[i], u)) committed++;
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
                        ? 1f / System.Math.Max(fromCover, 1f) / (1f + committed)
                        : TargetSpread.Score(ot.opportunity, ot.threat, distance, req.maxRange, committed, false, capacity);
                    if (score <= bestScore) continue;

                    if (!w.WeaponInfo.overHorizon && !u.LineOfSight(a.transform.position - Vector3.up * a.definition.spawnOffset.y, 1000f)) continue;
                    bestScore = score;
                    best = u;
                    bestStation = w;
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
                if (!m.Sendable || m.Engaged) continue;
                if (who != null && !who(m)) continue;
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
                        fired++;
                        shots++;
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
            float d = Mathf.Max(to.magnitude, 1f);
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

        public int SplashShots { get; private set; }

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
    }
}
