using System;
using System.Collections.Generic;
using CoreGameAccess = BoscaliSummer.Core.Game.GameAccess;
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
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        private readonly OutnumberedJudge judge = new OutnumberedJudge();
        private float outnumberedClock;
        private readonly Unit[] othersTargets = new Unit[FormationCatalog.MaxSlots];

        public int LastHostiles { get; private set; }

        public int FallBacks { get; private set; }

        private static float FallBackRatio => WingSettings.Instance != null ? WingSettings.Instance.FallBackRatio.Value : 0f;

        private readonly HashSet<Unit> destroyedReported = new HashSet<Unit>();

        private void ResetCombat()
        {
            claims.ClearAll();
            destroyedReported.Clear();
            reallocateClock = 0f;
            outnumberedClock = 0f;
            judge.Reset();
            LastHostiles = 0;
        }

        public bool MayEngage(out int hostiles, out int members, Func<WingMember, bool> who = null) => Odds(out hostiles, out members, true, who);

        private bool Odds(out int hostiles, out int members, bool order, Func<WingMember, bool> who = null)
        {
            hostiles = 0;
            members = 0;
            Vec3 sum = default;
            Aircraft any = null;
            foreach (WingMember m in Members)
            {
                if (m.Released || m.OnGround || m.Recovery != null || !m.Alive || (who != null && !who(m))) continue;
                members++;
                sum += m.Aircraft.GlobalPosition().ToVec3();
                any = m.Aircraft;
            }
            if (members == 0) return true;
            hostiles = CountHostiles(any, sum / members);
            return order ? judge.AllowEngage(hostiles, members, FallBackRatio, missionTime) : !judge.Holds(hostiles, members, FallBackRatio);
        }

        private float hostilesAt = float.NegativeInfinity;
        private int hostilesNear;

        public int HostilesNear()
        {
            if (missionTime - hostilesAt < 1f && missionTime >= hostilesAt) return hostilesNear;
            hostilesAt = missionTime;
            Aircraft from = Player;
            Vec3 centre = from != null ? from.GlobalPosition().ToVec3() : Vec3.Zero;
            if (from == null)
            {
                int n = 0;
                foreach (WingMember m in Members)
                {
                    if (m.Released || !m.Alive) continue;
                    from = from ?? m.Aircraft;
                    centre += m.Last.Pos;
                    n++;
                }
                if (n > 0) centre *= 1f / n;
            }
            hostilesNear = from != null ? CountHostiles(from, centre) : 0;
            return hostilesNear;
        }

        private readonly ThreatRow[] threats = new ThreatRow[WingThreatList.Max];
        private float threatsAt = float.NegativeInfinity;
        private int threatCount;

        public int Threats(out ThreatRow[] rows)
        {
            rows = threats;
            if (missionTime - threatsAt < 1f && missionTime >= threatsAt) return threatCount;
            threatsAt = missionTime;
            threatCount = 0;
            Aircraft from = Player;
            FactionHQ hq = from != null ? from.NetworkHQ : null;
            if (hq == null || hq.trackingDatabase == null) return 0;
            Vec3 us = from.GlobalPosition().ToVec3();
            float r2 = WingThreatList.RadiusMetres * WingThreatList.RadiusMetres;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo t = pair.Value;
                if (t == null || !t.TryGetUnit(out Unit u) || !(u is Aircraft enemy) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                Vec3 at = t.GetPosition().ToVec3();
                Vec3 d = at - us;
                float sq = d.X * d.X + d.Z * d.Z;
                if (sq > r2) continue;
                float bearing = WingThreatList.Bearing(d.X, d.Z);
                UnityEngine.Vector3 fwd = enemy.transform.forward;
                float heading = WingThreatList.Bearing(fwd.x, fwd.z);
                var row = new ThreatRow
                {
                    Id = u.persistentID.Id, Kind = ThreatKind.Air, RangeM = (float)Math.Sqrt(sq), BearingDeg = bearing,
                    Code = enemy.definition != null && !string.IsNullOrEmpty(enemy.definition.code) ? enemy.definition.code : null,
                    Hot = WingThreatList.Hot(heading, (bearing + 180f) % 360f),
                };
                WingThreatList.Insert(threats, ref threatCount, row);
            }
            return threatCount;
        }

        private static bool IsAirThreat(FactionHQ hq, Aircraft enemy) =>
            OutnumberedJudge.IsAirThreat(hq.IsTargetPositionAccurate(enemy, TargetAccuracyMetres), enemy.radarAlt,
                enemy.definition != null ? enemy.definition.roleIdentity.antiAir : 0f);

        private static int CountHostiles(Aircraft a, Vec3 centre)
        {
            FactionHQ hq = a != null ? a.NetworkHQ : null;
            if (hq == null || hq.trackingDatabase == null) return 0;
            float r2 = OutnumberedJudge.RadiusMetres * OutnumberedJudge.RadiusMetres;
            int n = 0;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo t = pair.Value;
                if (t == null || !t.TryGetUnit(out Unit u) || !(u is Aircraft enemy) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                if ((t.GetPosition().ToVec3() - centre).SqrLength > r2) continue;

                if (IsAirThreat(hq, enemy)) n++;
            }
            return n;
        }

        public bool NearestAirThreat(Aircraft listener, out Vec3 pos, out Vec3 vel, out string type) =>
            NearestAirThreat(listener, out pos, out vel, out type, out _);

        private bool NearestAirThreat(Aircraft listener, out Vec3 pos, out Vec3 vel, out string type, out Unit unit)
        {
            pos = vel = default;
            type = null;
            unit = null;
            FactionHQ hq = listener != null ? listener.NetworkHQ : null;
            if (hq == null || hq.trackingDatabase == null) return false;
            Vec3 from = listener.GlobalPosition().ToVec3();
            float best = float.MaxValue;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo t = pair.Value;
                if (t == null || !t.TryGetUnit(out Unit u) || !(u is Aircraft enemy) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                if (!IsAirThreat(hq, enemy)) continue;
                Vec3 at = t.GetPosition().ToVec3();
                float d = (at - from).SqrLength;
                if (d >= best) continue;
                best = d;
                pos = at;
                vel = enemy.rb != null ? enemy.rb.velocity.ToVec3() : Vec3.Zero;
                type = enemy.unitName;
                unit = enemy;
            }
            return type != null;
        }

        public int KnownContacts(ContactWatch watch, bool air, ContactSample[] into, Unit[] units, Vec3[] tracked)
        {
            Aircraft any = null;
            foreach (WingMember m in Members)
                if (!m.Released && m.Alive && !m.OnGround)
                {
                    any = m.Aircraft;
                    break;
                }
            FactionHQ hq = any != null ? any.NetworkHQ : null;
            if (hq == null || hq.trackingDatabase == null) return 0;
            int n = 0;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                if (n >= into.Length || n >= units.Length || n >= tracked.Length) break;
                TrackingInfo t = pair.Value;
                if (t == null || !t.TryGetUnit(out Unit u) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                bool isAir;
                if (u is Aircraft enemy)
                {
                    if (!air || !IsAirThreat(hq, enemy)) continue;
                    isAir = true;
                }
                else if (watch.Ground && (u is GroundVehicle || u is Ship)) isAir = false;
                else continue;
                Vec3 at = t.GetPosition().ToVec3();
                float nearest = float.MaxValue;
                foreach (WingMember m in Members)
                {
                    if (m.Released || !m.Alive || m.OnGround) continue;
                    nearest = System.Math.Min(nearest, (m.Last.Pos - at).Length);
                }
                if (!watch.Considers(isAir, nearest)) continue;
                into[n] = new ContactSample { Id = pair.Key.Id, Air = isAir, Distance = nearest };
                units[n] = u;
                tracked[n] = at;
                n++;
            }
            return n;
        }

        private void JudgeOdds(float dt)
        {
            if ((outnumberedClock += dt) < 1f) return;
            float step = outnumberedClock;
            outnumberedClock = 0f;
            int engaged = 0;
            Vec3 sum = default;
            Aircraft any = null;
            foreach (WingMember m in Members)
            {
                if (!m.Engaged || m.Released || !m.Alive || !InNativeCombat(m)) continue;
                engaged++;
                sum += m.Aircraft.GlobalPosition().ToVec3();
                any = m.Aircraft;
            }
            if (engaged == 0)
            {
                if (judge.Overridden) judge.Reset();
                else judge.Idle();
                return;
            }
            if (Attacking)
            {
                judge.Idle();
                return;
            }
            LastHostiles = CountHostiles(any, sum / engaged);
            if (!judge.Update(LastHostiles, engaged, FallBackRatio, step)) return;
            foreach (WingMember m in Members)
                if (m.Engaged) TakeBack(m, TransitionReason.Outnumbered);
            FallBacks++;
            judge.Reset();
            WingToast.Show($"Outnumbered {LastHostiles} to {engaged}; falling back");
        }

        private static MissileThreat ReadThreat(WingMember m)
        {
            Aircraft a = m.Aircraft;
            MissileWarning warning = a.GetMissileWarningSystem();
            List<Missile> known = warning != null ? warning.knownMissiles : null;
            Missile nearest = null, current = null;
            float nearestSqr = float.MaxValue, currentSqr = float.MaxValue;
            if (known != null)
            {
                GlobalPosition at = a.GlobalPosition();
                foreach (Missile x in known)
                {
                    if (x == null || x.disabled) continue;
                    float d = FastMath.SquareDistance(x.GlobalPosition(), at);
                    if (d < nearestSqr)
                    {
                        nearestSqr = d;
                        nearest = x;
                    }
                    if (ReferenceEquals(x, m.ThreatMissile)) currentSqr = d;
                    if (ReferenceEquals(x, m.ThreatMissile)) current = x;
                }
            }

            Missile missile = current != null && MissileDefence.KeepCurrent(currentSqr, nearestSqr) ? current : nearest;
            if (missile == null)
            {
                m.ThreatMissile = null;
                return default;
            }
            if (!ReferenceEquals(missile, m.ThreatMissile))
            {
                m.ThreatMissile = missile;
                m.ThreatSerial++;
                string seeker = missile.GetSeekerType();

                if (seeker != m.ThreatSeekerType)
                {
                    m.ThreatSeekerType = seeker;
                    m.ThreatChoice = a.countermeasureManager != null ? a.countermeasureManager.ChooseCountermeasure(missile) : "";
                }
                m.ThreatSeeker = m.ThreatChoice == "IR" ? WingMissileSeeker.Infrared : WingMissileSeeker.Radar;
                WingLog.Verbose($"[Wing] #{m.Number} missile inbound ({seeker}; {m.ThreatSeeker})");
            }
            return new MissileThreat
            {
                Present = true, Id = m.ThreatSerial, Pos = missile.GlobalPosition().ToVec3(), Seeker = m.ThreatSeeker,
                Vel = missile.rb != null ? missile.rb.velocity.ToVec3() : Vec3.Zero,
            };
        }

        private void SenseThreat(WingMember m)
        {
            FormationPilot brain = m.Brain;
            brain.Threat = ReadThreat(m);
            brain.GuardOff = brain.Pressing = false;
            if (!brain.Threat.Present) return;
            WingDoctrine d = DoctrineFor(m);
            brain.GuardOff = d.Guard == MissileGuard.Off;
            brain.Pressing = d.Response == MissileResponse.Press && GuidingOwnMissile(m.Aircraft);
        }

        private static readonly HarmonyLib.AccessTools.FieldRef<Radar, List<Missile>> GuidedMissiles =
            HarmonyLib.AccessTools.FieldRefAccess<Radar, List<Missile>>("guidedMissiles");

        private static bool GuidingOwnMissile(Aircraft a)
        {
            if (!(a.radar is Radar radar) || radar == null) return false;
            List<Missile> guided = GuidedMissiles(radar);
            if (guided == null) return false;
            foreach (Missile x in guided)
                if (x != null && !x.disabled) return true;
            return false;
        }

        private void EndDefence(WingMember m)
        {
            m.Brain.EndDefence(missionTime, Events);
            m.ThreatMissile = null;
            if ((object)m.Aircraft != null && m.Aircraft != null) Trigger(m.Aircraft, false);
        }

        private static void Trigger(Aircraft a, bool on)
        {
            if (a.countermeasureManager == null || a.countermeasureTrigger == on) return;
            if (on && a.countermeasureManager.activeIndex == byte.MaxValue) return;
            a.Countermeasures(on, a.countermeasureManager.activeIndex);
        }

        private readonly List<Unit> onSix = new List<Unit>();

        public int PairOf(WingMember m)
        {
            WingFrame f = FrameOf(m);
            int slot = m.Brain.Slot;
            return f == null || slot < 0 || slot >= f.Slots.Length ? 0 : f.Slots[slot].Element;
        }

        public int ClearMySix(out int engaged)
        {
            engaged = 0;
            onSix.Clear();
            Aircraft p = Player;
            FactionHQ hq = p != null ? p.NetworkHQ : null;
            if (hq == null || hq.trackingDatabase == null) return 0;
            Vec3 at = p.GlobalPosition().ToVec3(), fwd = p.transform.forward.ToVec3();
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
            {
                TrackingInfo t = pair.Value;
                if (t == null || !t.TryGetUnit(out Unit u) || !(u is Aircraft) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                if (!hq.IsTargetPositionAccurate(u, TargetAccuracyMetres)) continue;
                if (ClearSix.OnSix(t.GetPosition().ToVec3() - at, fwd, ClearSix.RangeMetres) && onSix.Count < TargetAllocator.MaxTargets) onSix.Add(u);
            }
            if (onSix.Count > 0) engaged = Attack(onSix);
            return onSix.Count;
        }

        private void FollowOn(WingMember m, TransitionReason reason)
        {
            WingConfig cfg = WingSettings.Instance;
            if (cfg == null || !CombatDoctrine.FollowOn(reason, cfg.AfterWinchester.Value, cfg.AfterBingo.Value, out RecoveryIntent intent)) return;
            string why = reason == TransitionReason.Fuel ? "bingo fuel" : "Winchester";

            bool going = Recover(m, intent);
            if (!going && intent == RecoveryIntent.Refit) going = Recover(m, intent = RecoveryIntent.Rtb);

            if (going && intent == RecoveryIntent.Rtb && reason == TransitionReason.Fuel) return;
            WingToast.Show(going
                ? $"#{m.Number} {why}; {(intent == RecoveryIntent.Refit ? "going to refit" : "returning to base")}"
                : $"#{m.Number} {why}; no field to return to");
        }

        public void Spread(Aircraft a, List<WeaponStation> stations, ref CombatAI.TargetSearchResults result)
        {
            WingMember self = null;
            foreach (WingMember m in Members)
                if (ReferenceEquals(m.Aircraft, a)) self = m;
            if (self == null || !self.Engaged || self.AssignedTarget != null || a.NetworkHQ == null || a.NetworkHQ.trackingDatabase == null) return;
            WingDoctrine doctrine = DoctrineFor(self);
            int others = 0;
            foreach (WingMember m in Members)
            {
                if (ReferenceEquals(m, self) || !m.Engaged || others >= othersTargets.Length) continue;
                Unit t = NativeTarget(m);
                if (t != null) othersTargets[others++] = t;
            }
            List<Unit> playerTargets = Player != null && Player.weaponManager != null ? Player.weaponManager.GetTargetList() : null;
            GlobalPosition at = a.GlobalPosition();
            Unit best = null;
            WeaponStation bestStation = null;
            float bestScore = 0f;
            foreach (KeyValuePair<PersistentID, TrackingInfo> pair in a.NetworkHQ.trackingDatabase)
            {
                TrackingInfo tracking = pair.Value;
                if (tracking == null || !tracking.TryGetUnit(out Unit u) || u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == a.NetworkHQ) continue;
                if (!a.NetworkHQ.IsTargetPositionAccurate(u, TargetAccuracyMetres)) continue;
                if (!WeaponsFilter.AllowsTarget(doctrine.Weapons, IsAir(u))) continue;
                float range = FastMath.Distance(tracking.GetPosition(), at);
                int committed = 0;
                for (int i = 0; i < others; i++)
                    if (ReferenceEquals(othersTargets[i], u)) committed++;
                bool players = playerTargets != null && playerTargets.Contains(u);
                for (int s = 0; s < stations.Count; s++)
                {
                    WeaponStation w = stations[s];
                    if (!UsableBy(self, doctrine, w)) continue;
                    OpportunityThreat ot = CombatAI.AnalyzeTarget(w, a, tracking, 0f, range, 100f);
                    if (ot.opportunity <= 0f) continue;
                    int capacity = u is Missile ? 1 : TargetSpread.Capacity(w.WeaponInfo.CalcAttacksNeeded(u));
                    float score = TargetSpread.Score(ot.opportunity, ot.threat, range, w.WeaponInfo.targetRequirements.maxRange, committed, players, capacity);
                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = u;
                    bestStation = w;
                }
            }
            for (int i = 0; i < others; i++) othersTargets[i] = null;
            if (best == null || (ReferenceEquals(best, result.target) && ReferenceEquals(bestStation, result.chosenWeaponStation))) return;
            result = new CombatAI.TargetSearchResults(best, bestStation, result.opportunity, result.outOfAmmo);
        }

        public static float EcmSeconds = 60f;

        public int Ecm(Func<WingMember, bool> who, out bool started)
        {
            int capable = 0, jamming = 0;
            foreach (WingMember m in Members)
            {
                if (m.Released || !m.Alive || m.OnGround || (who != null && !who(m)) || !m.Jammer.HasJammer(m.Aircraft)) continue;
                capable++;
                if (!float.IsNaN(m.JamUntil)) jamming++;
            }
            started = jamming == 0;
            if (capable == 0) return 0;
            foreach (WingMember m in Members)
            {
                if (m.Released || !m.Alive || m.OnGround || (who != null && !who(m)) || !m.Jammer.HasJammer(m.Aircraft)) continue;
                m.JamUntil = started ? missionTime + EcmSeconds : float.NaN;
            }
            WingLog.Logger.LogInfo($"[Wing] ECM {(started ? "on" : "off")} for {capable} aircraft");
            return capable;
        }

        private void StepJammers()
        {
            foreach (WingMember m in Members)
            {
                if (float.IsNaN(m.JamUntil)) continue;

                if (missionTime >= m.JamUntil || m.Released || !m.Alive || m.OnGround || (m.Recovery != null && m.Recovery.Phase >= RecoveryPhase.Landing))
                {
                    m.JamUntil = float.NaN;
                    continue;
                }
                m.Jammer.Pulse(m.Aircraft);
            }
        }

        public static float GuardSeconds = 0.5f;
        private float guardClock;
        private readonly bool[] guardFighting = new bool[ElementRoster.MaxElements];

        private static float Horizontal(Vec3 p, Waypoint c)
        {
            float dx = p.X - c.X, dz = p.Z - c.Z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        private WingTask GuardedTask(int e)
        {
            if (e < 0 || e >= ElementRoster.MaxElements || (e > 0 && !Roster.InUse(e))) return null;
            WingPlanner p = PlannerOf(e);
            return p != null && p.Active && p.Current != null && p.Current.GuardRadius > 0f ? p.Current : null;
        }

        private void GuardAreas(float dt)
        {
            if ((guardClock += dt) < GuardSeconds) return;
            guardClock = 0f;
            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                WingTask area = GuardedTask(e);
                if (area == null)
                {
                    guardFighting[e] = false;
                    continue;
                }
                FactionHQ hq = null;
                bool idle = false;
                int element = e;
                foreach (WingMember m in Members)
                {
                    if (m.Released || !m.Alive || m.OnGround || m.Recovery != null || ElementOf(m) != e) continue;
                    if (hq == null && m.Aircraft != null) hq = m.Aircraft.NetworkHQ;
                    if (!m.Engaged && DoctrineFor(m).Targets != TargetPolicy.Hold && !m.Bingo.Bingo) idle = true;
                }
                if (!idle || hq == null || hq.trackingDatabase == null) continue;
                Unit threat = null;
                foreach (KeyValuePair<PersistentID, TrackingInfo> pair in hq.trackingDatabase)
                {
                    TrackingInfo t = pair.Value;
                    if (t == null || !t.TryGetUnit(out Unit u) || !(u is Aircraft enemy) || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq) continue;
                    if (!AreaGuard.Inside(area, t.GetPosition().ToVec3())) continue;

                    if (!IsAirThreat(hq, enemy)) continue;
                    threat = u;
                    break;
                }
                if (threat == null)
                {
                    guardFighting[e] = false;
                    continue;
                }

                if (!Odds(out _, out _, false, m => ElementOf(m) == element)) continue;

                int n = EngageAll(m => ElementOf(m) == element && !m.Engaged && DoctrineFor(m).Targets != TargetPolicy.Hold
                    && AreaGuard.MayEngage(area, Horizontal(m.Last.Pos, area.Center), missionTime - m.TakenBackAt));
                if (n > 0 && !guardFighting[e])
                    WingLog.Logger.LogInfo($"[Wing] element {ElementRoster.Letter(e)} {AreaGuard.Word(area)}: {threat.unitName} inside the area, {n} engaging");
                guardFighting[e] = n > 0 || guardFighting[e];
            }
        }

        public int Engage(Func<WingMember, bool> who = null)
        {
            Unclaim(who);
            return EngageAll(who);
        }

        private int EngageAll(Func<WingMember, bool> who = null)
        {
            int n = 0;
            foreach (WingMember m in Members)
            {
                if (!m.Sendable) continue;
                if (who != null && !who(m)) continue;

                if (!m.Engaged && Unready(m) != null) continue;
                m.AssignedTarget = null;
                m.Pilot.SetPrimaryTarget(null);
                if (m.Engaged)
                {
                    n++;
                    continue;
                }
                PilotBaseState combat = NativeCombatState(m.Pilot);
                if (combat == null) continue;
                EndDefence(m);
                m.Engaged = true;
                m.NoTargetClock = 0f;

                if (m.Pilot.flightInfo != null) m.Pilot.flightInfo.EnemyContact = true;
                m.Pilot.SwitchState(combat);
                if (!ReferenceEquals(m.Pilot.currentState, combat))
                {
                    m.Engaged = false;
                    continue;
                }
                Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Engaged, Reason = TransitionReason.Commanded });
                n++;
            }
            return n;
        }

        public string WhyNoneFight(Func<WingMember, bool> who)
        {
            string why = null;
            foreach (WingMember m in Members)
            {
                if (m.Released || !m.Alive || (who != null && !who(m))) continue;
                string s = m.OnGround ? "on the ground" : m.Recovery != null ? "going home" : m.Settle != null ? "landing at its point"
                    : Unready(m) ?? "cannot enter combat";
                why = (why == null ? "" : why + ", ") + "#" + m.Number + " " + s;
            }
            return why ?? "no wingman in the scope";
        }

        public static float NativeCombatFuel = 0.2f;

        private string Unready(WingMember m) =>
            m.Bingo.Bingo || m.Aircraft.GetFuelLevel() <= NativeCombatFuel ? "low on fuel"
            : AmmoFraction(m) <= 0f ? "out of munitions"
            : null;

        public static float ReallocateSeconds = 1f;

        private readonly AttackClaims claims = new AttackClaims();
        private readonly Unit[,] setTargets = new Unit[AttackClaims.MaxSets, TargetAllocator.MaxTargets];
        private readonly int[] setCount = new int[AttackClaims.MaxSets];
        private readonly bool[,] setWasAlive = new bool[AttackClaims.MaxSets, TargetAllocator.MaxTargets];
        private readonly List<uint> claimIds = new List<uint>(FormationCatalog.MaxSlots);
        private readonly Unit[] attackTargets = new Unit[TargetAllocator.MaxTargets];
        private float reallocateClock;

        private bool Attacking
        {
            get
            {
                for (int s = 0; s < AttackClaims.MaxSets; s++)
                    if (claims.Active(s) && setCount[s] > 0) return true;
                return false;
            }
        }

        private void Unclaim(Func<WingMember, bool> who)
        {
            if (who == null)
            {
                claims.ClearAll();
                return;
            }
            foreach (WingMember m in Members)
                if ((object)m.Aircraft != null && who(m)) claims.Release(m.Aircraft.persistentID.Id);
        }
        private readonly bool[] canAttack = new bool[FormationCatalog.MaxSlots * TargetAllocator.MaxTargets];
        private readonly float[] keepScale = new float[FormationCatalog.MaxSlots];
        private readonly float[] targetDistance = new float[FormationCatalog.MaxSlots * TargetAllocator.MaxTargets];
        private readonly bool[] targetAlive = new bool[TargetAllocator.MaxTargets];
        private readonly int[] currentTarget = new int[FormationCatalog.MaxSlots], nextTarget = new int[FormationCatalog.MaxSlots];
        private readonly WingMember[] engagedNow = new WingMember[FormationCatalog.MaxSlots];
        private readonly float[] targetLost = new float[FormationCatalog.MaxSlots];

        public int AssignedCount
        {
            get
            {
                int n = 0;
                foreach (WingMember m in Members)
                    if (m.Engaged && m.AssignedTarget != null) n++;
                return n;
            }
        }

        public int Attack(IReadOnlyList<Unit> targets, Func<WingMember, bool> who = null)
        {
            int n = EngageAll(who);

            claimIds.Clear();
            foreach (WingMember m in Members)
                if (m.Engaged && !m.Released && m.Alive && (object)m.Aircraft != null && (who == null || who(m)))
                    claimIds.Add(m.Aircraft.persistentID.Id);
            if (n == 0 || claimIds.Count == 0) return n;
            int set = claims.Claim(claimIds);
            setCount[set] = 0;
            if (targets != null)
                foreach (Unit u in targets)
                    if (u != null && !u.disabled && setCount[set] < TargetAllocator.MaxTargets)
                    {
                        setWasAlive[set, setCount[set]] = true;
                        setTargets[set, setCount[set]++] = u;
                    }
            if (setCount[set] == 0) claims.End(set);
            reallocateClock = 0f;
            Allocate(0f);
            return n;
        }

        private void Allocate(float dt)
        {
            for (int s = 0; s < AttackClaims.MaxSets; s++)
                if (claims.Active(s)) Allocate(s, dt);
        }

        private void Allocate(int set, float dt)
        {
            int attackCount = setCount[set];
            if (attackCount == 0)
            {
                claims.End(set);
                return;
            }
            bool any = false;
            for (int t = 0; t < attackCount; t++)
            {
                attackTargets[t] = setTargets[set, t];
                targetAlive[t] = attackTargets[t] != null && !attackTargets[t].disabled;
                any |= targetAlive[t];

                if (setWasAlive[set, t] && !targetAlive[t] && destroyedReported.Add(attackTargets[t])) Destroyed(attackTargets[t]);
                setWasAlive[set, t] = targetAlive[t];
            }
            int k = 0;
            foreach (WingMember m in Members)
                if (m.Engaged && !m.Released && m.Alive && (object)m.Aircraft != null && InNativeCombat(m) && k < engagedNow.Length &&
                    claims.SetOf(m.Aircraft.persistentID.Id) == set) engagedNow[k++] = m;
            if (k == 0)
            {
                claims.End(set);
                return;
            }
            if (!any)
            {
                claims.End(set);
                for (int i = 0; i < k; i++) Assign(engagedNow[i], null);
                return;
            }
            for (int i = 0; i < k; i++)
            {
                WingMember m = engagedNow[i];
                currentTarget[i] = -1;
                targetLost[i] = m.TargetLost;
                Vec3 at = m.Aircraft.GlobalPosition().ToVec3();
                for (int t = 0; t < attackCount; t++)
                {
                    int cell = i * attackCount + t;
                    canAttack[cell] = targetAlive[t] && CanAttack(m, attackTargets[t]);
                    targetDistance[cell] = targetAlive[t] ? (attackTargets[t].GlobalPosition().ToVec3() - at).Length : float.MaxValue;
                    if (ReferenceEquals(m.AssignedTarget, attackTargets[t])) currentTarget[i] = t;
                }
            }
            for (int i = 0; i < k; i++) keepScale[i] = engagedNow[i].Perks.KeepScale;
            TargetAllocator.Assign(k, attackCount, canAttack, targetDistance, targetAlive, currentTarget, targetLost, dt, nextTarget, keepScale);
            for (int i = 0; i < k; i++)
            {
                engagedNow[i].TargetLost = targetLost[i];
                Assign(engagedNow[i], nextTarget[i] >= 0 ? attackTargets[nextTarget[i]] : null);
            }
        }

        private void Destroyed(Unit target)
        {
            WingMember by = null;
            foreach (WingMember m in Members)
                if (ReferenceEquals(m.AssignedTarget, target))
                {
                    by = m;
                    break;
                }
            Events.Push(new WingEvent
            {
                Time = missionTime, Member = by != null ? by.Seat : -1, Kind = WingEventKind.TargetDestroyed,
                Element = (byte)(by != null ? ElementOf(by) : 0),
            });
        }

        internal static void Assign(WingMember m, Unit target)
        {
            if (ReferenceEquals(m.AssignedTarget, target)) return;
            WingLog.Verbose($"[Wing] #{m.Number} target {(target != null ? target.unitName : "own choice")}");
            m.AssignedTarget = target;
            m.Pilot?.SetPrimaryTarget(target);
        }

        private bool CanAttack(WingMember m, Unit t)
        {
            Aircraft a = m.Aircraft;

            TrackingInfo tracking = a.NetworkHQ != null ? a.NetworkHQ.GetTrackingData(t.persistentID) : null;
            if (tracking == null || a.weaponStations == null || !a.NetworkHQ.IsTargetPositionAccurate(t, TargetAccuracyMetres)) return false;

            WingDoctrine d = DoctrineFor(m);
            if (!WeaponsFilter.AllowsTarget(d.Weapons, IsAir(t))) return false;
            foreach (WeaponStation w in a.weaponStations)
                if (UsableBy(m, d, w) && CombatAI.AnalyzeTarget(w, a, tracking, 0f, -1f, 100f).opportunity > 0f) return true;
            return false;
        }

        public bool CanAttackAny(Unit target)
        {
            foreach (WingMember m in Members)
                if (m.Sendable && CanAttack(m, target)) return true;
            return false;
        }

        public static float TargetAccuracyMetres = 1000f, EnergyChargeMin = 0.6f;

        internal static bool Usable(Aircraft a, WeaponStation w) =>
            w != null && !w.Cargo && w.Ammo > 0 && w.WeaponInfo != null && !w.WeaponInfo.nuclear &&
            (!w.WeaponInfo.energy || (a.GetPowerSupply() != null && a.GetPowerSupply().GetCharge() >= EnergyChargeMin));

        public int Disengage(Func<WingMember, bool> who = null)
        {
            Unclaim(who);
            if (who == null) judge.Reset();
            int n = 0;
            foreach (WingMember m in Members)
                if (m.Engaged && (who == null || who(m)))
                {
                    TakeBack(m, TransitionReason.Commanded);
                    n++;
                }
            return n;
        }

        public Unit AssignedTarget(Aircraft a)
        {
            foreach (WingMember m in Members)
                if (ReferenceEquals(m.Aircraft, a)) return m.Engaged ? m.AssignedTarget : null;
            return null;
        }

        private static bool InNativeCombat(WingMember m) =>
            m.Pilot != null && m.Pilot.currentState != null &&
            (ReferenceEquals(m.Pilot.currentState, m.Pilot.AICombatState) || ReferenceEquals(m.Pilot.currentState, m.Pilot.AIHeloCombatState));

        private AnchorSample AnchorOf(int e)
        {
            WingPlanner p = e > 0 && e < ElementRoster.MaxElements ? planners[e] : null;
            if (p != null && p.Active) return p.Sample();
            return Planner.Active ? Planner.Sample() : AnchorNow();
        }

        private void SuperviseCombat(float dt)
        {
            GuardAreas(dt);
            StepJammers();
            foreach (WingMember m in Members)
            {
                if (!m.Engaged || m.Released || !m.Alive || !InNativeCombat(m)) continue;

                bool bingo = BingoNow(m, dt);
                Vec3 at = m.Aircraft.GlobalPosition().ToVec3();

                int e = ElementOf(m);
                WingTask area = GuardedTask(e);
                AnchorSample anchor = area == null ? AnchorOf(e) : default;
                float leash = AreaGuard.Leash(area);
                var s = new CombatSituation
                {
                    AnchorPresent = area != null || anchor.Present,
                    AnchorDistance = area != null ? new Vec3(at.X - area.Center.X, 0f, at.Z - area.Center.Z).Length
                        : anchor.Present ? (anchor.Pos - at).Length : 0f,
                    LeashMetres = leash,
                    Ammo = m.Ammo, Bingo = bingo,
                    NoTargetSeconds = m.NoTargetClock = NativeTarget(m) != null ? 0f : m.NoTargetClock + dt,
                };
                if (!CombatSupervisor.TakeBack(s, out TransitionReason reason)) continue;
                TakeBack(m, reason);
                FollowOn(m, reason);
            }
            JudgeOdds(dt);
            if (Attacking && (reallocateClock += dt) >= ReallocateSeconds)
            {
                float step = reallocateClock;
                reallocateClock = 0f;
                Allocate(step);
            }
        }

        public void TraceSwitch(Pilot pilot, PilotBaseState asked, PilotBaseState next)
        {
            foreach (WingMember m in Members)
            {
                if (!ReferenceEquals(m.Pilot, pilot)) continue;
                string from = pilot.currentState == null ? "none" : ReferenceEquals(pilot.currentState, m.State) ? "ours" : pilot.currentState.GetType().Name;
                string to = next == null ? "none" : ReferenceEquals(next, m.State) ? "ours" : next.GetType().Name;
                string redirected = ReferenceEquals(asked, next) ? "" : $" (asked {(asked == null ? "none" : asked.GetType().Name)})";
                WingLog.Verbose($"[Native] #{m.Number} state {from} -> {to}{redirected}, engaged {m.Engaged}, " +
                                      $"fuel {m.Aircraft.GetFuelLevel():0.00}, disabled {m.Aircraft.disabled}");
                return;
            }
        }

        public PilotBaseState LeaveNativeCombat(Pilot pilot, PilotBaseState next)
        {
            WingMember m = null;
            foreach (WingMember x in Members)
                if (ReferenceEquals(x.Pilot, pilot)) m = x;
            if (m == null || !m.Engaged || m.Released || !InNativeCombat(m) || ReferenceEquals(next, m.State)) return null;
            NativeExit exit = next != null && (ReferenceEquals(next, pilot.AILandingState) || ReferenceEquals(next, pilot.AIHeloLandingState)) ? NativeExit.Landing
                : next != null && ReferenceEquals(next, pilot.AIHeloTransportState) ? NativeExit.Transport
                : NativeExit.None;
            if (exit == NativeExit.None) return null;
            var s = new CombatSituation { Exit = exit, Ammo = 1f, Bingo = m.Bingo.Bingo };
            CombatSupervisor.TakeBack(s, out TransitionReason reason);
            Disengaged(m, reason);

            FollowOn(m, reason);
            return m.State;
        }

        private void TakeBack(WingMember m, TransitionReason reason)
        {
            if (m.Released) return;
            Disengaged(m, reason);
            if (m.Pilot != null && !m.Pilot.dead && !ReferenceEquals(m.Pilot.currentState, m.State)) m.Pilot.SwitchState(m.State);
        }

        private static Unit NativeTarget(WingMember m)
        {
            PilotBaseState state = m.Pilot?.currentState;
            if (state is AIPilotCombatModes plane) return CoreGameAccess.GetAiCurrentTarget(plane);
            if (state is AIHeloCombatState helo) return CoreGameAccess.GetAiHeloCurrentTarget(helo);
            return null;
        }

        private void Disengaged(WingMember m, TransitionReason reason)
        {
            Aircraft a = m.Aircraft;
            if (a != null && a.countermeasureTrigger) a.Countermeasures(false, a.countermeasureManager.activeIndex);
            m.Engaged = false;
            m.TakenBackAt = missionTime;
            m.AssignedTarget = null;

            if ((object)a != null) claims.Release(a.persistentID.Id);
            m.Pilot?.SetPrimaryTarget(null);

            m.ThreatSeekerType = null;

            if (reason == TransitionReason.Winchester) m.Winchester.Latched = true;
            m.Brain.FormUp(missionTime, Events);
            Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Disengaged, Reason = reason });
        }
    }
}
