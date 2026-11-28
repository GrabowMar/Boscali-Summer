using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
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
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        public static float BingoCheckSeconds = 1f, BingoFieldSeconds = 10f, TouchdownFieldRadius = 5000f;

        public static float RunwayListSeconds = 60f;

        public bool Recover(WingMember m, RecoveryIntent intent)
        {
            if (m.Released) return false;

            if (m.Recovery != null)
            {
                if (intent != RecoveryIntent.Refit || m.Recovery.Field.Field.Attached || !m.Recovery.Upgrade(intent)) return false;
                WingLog.Logger.LogInfo($"[Wing] #{m.Number} going to refit instead of the reserve");
                return true;
            }
            if (m.Engaged) TakeBack(m, TransitionReason.Commanded);
            EndDefence(m);
            if (m.Settle != null)
            {
                if (m.Job != null && m.Job.Task == SettleTask.Rescue) WingPilotRoster.Touch();
                m.Settle = null;
                m.Job = null;
                m.Brain.Track(m.Last, EngineSticks.ToPure(ControlWriter.Read(m.Aircraft.GetInputs())), m.Profile);
            }
            if (m.OnGround)
            {
                if (m.Ground.TaxiIn(m.Last, missionTime, Events, m.Seat))
                {
                    m.Recovery = RecoveryPilot.FromGround(m.Id, m.Ground, intent, m.Profile.Class);
                    return true;
                }
                m.PendingRecovery = intent;
                m.HasPendingRecovery = true;
                return true;
            }
            Airbase airbase = RecoveryField(m, intent);
            FieldTraffic field = airbase != null ? FieldRegistry.For(airbase) : null;
            if (field == null)
            {
                if (intent == RecoveryIntent.Rtb && m.Profile.Class == AirframeClass.FixedWing &&
                    FriendlyFields(m.Aircraft).Exists(b => b.AttachedAirbase))
                {
                    ReturnToReserve(m, "no land field; recovered to the carrier");
                    return true;
                }
                return false;
            }
            m.Recovery = new RecoveryPilot(m.Id, field, m.Profile.Class, intent, m.Seat);
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} {(intent == RecoveryIntent.Rtb ? "returning to base" : "going to refit")} at {airbase.name}");
            return true;
        }

        public int CallOffRecovery(Func<WingMember, bool> who = null)
        {
            int home = 0;
            foreach (WingMember m in Members)
            {
                if (m.Released || (m.Recovery == null && !m.HasPendingRecovery) || (who != null && !who(m))) continue;
                RecoveryPhase p = m.Recovery != null ? m.Recovery.Phase : RecoveryPhase.Approach;
                if (p == RecoveryPhase.Departing || p == RecoveryPhase.Done) continue;
                if (p != RecoveryPhase.Approach || m.Bingo.Bingo)
                {
                    home++;
                    continue;
                }
                m.Recovery?.Leave();
                m.Recovery = null;
                m.HasPendingRecovery = false;
                WingLog.Logger.LogInfo($"[Wing] #{m.Number} recovery called off; rejoining");
            }
            return home;
        }

        public int RecoverAll(RecoveryIntent intent, Func<WingMember, bool> who = null)
        {
            int n = 0;
            foreach (WingMember m in Members)
                if ((who == null || who(m)) && Recover(m, intent)) n++;
            return n;
        }

        private Airbase RecoveryField(WingMember m, RecoveryIntent intent)
        {
            List<Airbase> fields = FriendlyFields(m.Aircraft);
            bool deckOk = m.Profile.Class != AirframeClass.FixedWing && intent == RecoveryIntent.Rtb;
            if (!deckOk) fields.RemoveAll(b => b.AttachedAirbase);
            if (LaunchField != null && fields.Contains(LaunchField)) return LaunchField;
            return fields.Count > 0 ? fields[0] : null;
        }

        private bool StepRecovery(WingMember m, WingFrame frame, float dt)
        {
            if (m.ReserveNow)
            {
                ReturnToReserve(m, "no field to take it after landing");
                return true;
            }
            RecoveryPilot r = m.Recovery;
            switch (r.Phase)
            {
                case RecoveryPhase.Approach:

                    SenseThreat(m);
                    FlightIntent intent = r.ApproachIntent(m.Last, m.Profile, missionTime, dt, out bool handOver,
                        m.Brain.Threat.Present || m.Brain.Defence.Active);
                    ControlWriter.Fly(m.Aircraft, m.Brain.FlyIntent(intent, frame, m.Last, m.Profile, dt), m.Profile.Class);
                    Trigger(m.Aircraft, m.Brain.LastDefence.Countermeasures);
                    if (!handOver) return true;

                    r.LandingBegun(missionTime);
                    WingLog.Logger.LogInfo($"[Wing] #{m.Number} handed to the game's landing");
                    if (!NativeLandingBridge.Begin(m) && r.Phase == RecoveryPhase.Landing) r.LandingFailed(missionTime, Events, m.Seat);
                    return true;
                case RecoveryPhase.Released:
                    WingToast.Show($"#{m.Number} could not land; back to the reserve");
                    ReturnToReserve(m, $"{r.FailedLandings} failed landings");
                    return true;
                default:
                    return false;
            }
        }

        private void StepRecoveryGround(WingMember m)
        {
            Aircraft a = m.Aircraft;
            if (m.ListedAt != null && (!m.Recovery.Ground.ArrivingOnRunway || missionTime > m.ListedUntil)) Unlist(m);
            RecoveryAction action = m.Recovery.Update(missionTime, a.GetFuelLevel(), AmmoFraction(a), Events, m.Seat);
            if (action == RecoveryAction.Reserve)
            {
                Release(m, "back in the reserve");
                return;
            }
            if (action != RecoveryAction.Service) return;
            Service(a);
            FieldTraffic field = m.Recovery.Ground.Field;
            m.Recovery.Serviced(missionTime, LineupPlanner.Abreast(field.Runway.Width, m.Profile.SpanM), Events, m.Seat);
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} refuelled and rearmed; departing again");
        }

        private void AirborneAfterGround(WingMember m)
        {
            m.Flew = true;
            ReleasePad(m);
            m.Recovery = null;
            if (!m.HasPendingRecovery) return;
            m.HasPendingRecovery = false;
            Recover(m, m.PendingRecovery);
        }

        public PilotBaseState LeaveNativeLanding(Pilot pilot, PilotBaseState next)
        {
            WingMember m = null;
            foreach (WingMember x in Members)
                if (ReferenceEquals(x.Pilot, pilot)) m = x;
            if (m == null || m.Released || m.Recovery == null || m.Recovery.Phase != RecoveryPhase.Landing) return null;
            if (ReferenceEquals(next, m.State) || !NativeLandingBridge.Landing(pilot)) return null;
            try
            {
                bool down = m.Aircraft.radarAlt < 2f;
                bool touchdown = (next != null && ReferenceEquals(next, pilot.AITaxiState)) || (down && ReferenceEquals(next, pilot.parkedState));
                if (touchdown) Touchdown(m);
                else
                {
                    NativeLandingBridge.LeavePad(pilot, m.Aircraft);
                    m.Recovery.LandingFailed(missionTime, Events, m.Seat);
                    WingLog.Logger.LogInfo($"[Wing] #{m.Number} landing failed ({(next == null ? "no runway" : next.GetType().Name)}); approaching again");
                }
            }
            catch (Exception e)
            {
                WingLog.Logger.LogError($"[Wing] #{m.Number} leaving the game's landing failed: {e}");
                m.ReserveNow = true;
            }
            return m.State;
        }

        private void Touchdown(WingMember m)
        {
            m.PadHeld = m.Profile.Class != AirframeClass.FixedWing;
            Aircraft a = m.Aircraft;
            Airbase airbase = NativeLandingBridge.Field(m.Pilot) ?? NearestAirbase(a.transform.position);
            FieldTraffic field = airbase != null && !airbase.AttachedAirbase ? FieldRegistry.For(airbase) : null;
            if (field == null)
            {
                NativeLandingBridge.Deregister(airbase, a);
                m.ReserveNow = true;
                return;
            }
            m.ListedAt = airbase;
            m.ListedUntil = missionTime + RunwayListSeconds;
            Transform t = a.transform;
            Rigidbody rb = a.rb;
            var s = new AircraftState
            {
                Pos = a.GlobalPosition().ToVec3(), Fwd = t.forward.ToVec3(), Up = t.up.ToVec3(), Right = t.right.ToVec3(),
                Vel = rb != null ? rb.velocity.ToVec3() : Vec3.Zero, RadarAlt = a.radarAlt,
            };
            m.Recovery.Landed(field, s, missionTime, Events, m.Seat);
            m.Ground = m.Recovery.Ground;
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} down at {airbase.name}; taxiing in");
        }

        private void SuperviseLandings()
        {
            foreach (WingMember m in Members)
            {
                RecoveryPilot r = m.Recovery;
                bool blocked = m.EjectBlocked;
                m.EjectBlocked = false;
                if (m.Released || r == null || r.Phase != RecoveryPhase.Landing || !NativeLandingBridge.Landing(m.Pilot)) continue;
                LogLandingMode(m);
                if (!blocked && !r.LandingOverdue(missionTime)) continue;
                string why = blocked ? "the game's landing gave up" : "landing overdue";
                if (m.Aircraft.radarAlt < 2f)
                {
                    Touchdown(m);
                    WingLog.Logger.LogInfo($"[Wing] #{m.Number} {why} on the ground; taken back there");
                }
                else
                {
                    NativeLandingBridge.LeavePad(m.Pilot, m.Aircraft);
                    r.LandingFailed(missionTime, Events, m.Seat);
                    WingLog.Logger.LogInfo($"[Wing] #{m.Number} {why}; approaching again");
                }
                NativeLandingBridge.TakeBack(m);
            }
        }

        public static float LandingModeSeconds = 0.5f;

        public bool Landing(Aircraft a)
        {
            foreach (WingMember m in Members)
                if (ReferenceEquals(m.Aircraft, a)) return !m.Released && m.Recovery != null && m.Recovery.Phase == RecoveryPhase.Landing;
            return false;
        }

        private void LogLandingMode(WingMember m)
        {
            if ((m.LandingModeClock += Time.fixedDeltaTime) < LandingModeSeconds) return;
            m.LandingModeClock = 0f;
            string mode = NativeLandingBridge.Mode(m.Pilot);
            if (mode == m.LandingMode) return;
            Aircraft a = m.Aircraft;
            Airbase field = NativeLandingBridge.Field(m.Pilot);
            float toField = field != null ? (field.transform.position - a.transform.position).magnitude : -1f;
            WingLog.Verbose($"[Recovery] #{m.Number} game landing {(m.LandingMode.Length > 0 ? m.LandingMode : "start")} -> " +
                                  $"{(mode.Length > 0 ? mode : "left")} at t={missionTime:0}: {toField:0} m from the field, radar alt " +
                                  $"{a.radarAlt:0}, speed {a.speed:0}, gear {a.gearState}");
            m.LandingMode = mode;
        }

        private static void ReleasePad(WingMember m)
        {
            if (!m.PadHeld) return;
            m.PadHeld = false;
            NativeLandingBridge.LeavePad(m.Pilot, m.Aircraft);
        }

        private static void Unlist(WingMember m)
        {
            if (m.ListedAt == null) return;
            if ((object)m.Aircraft != null) NativeLandingBridge.Deregister(m.ListedAt, m.Aircraft);
            m.ListedAt = null;
        }

        private void CheckBingo(WingMember m, float dt)
        {
            if (BingoNow(m, dt)) FollowOn(m, TransitionReason.Fuel);
        }

        private bool BingoNow(WingMember m, float dt)
        {
            m.BingoClock += dt;
            if (m.BingoClock < BingoCheckSeconds) return false;
            float step = m.BingoClock;
            m.BingoClock = 0f;
            if (m.BingoField == null || missionTime - m.BingoFieldAt > BingoFieldSeconds)
            {
                m.BingoField = RecoveryField(m, RecoveryIntent.Rtb);
                m.BingoFieldAt = missionTime;
            }
            if (m.BingoField == null) return false;
            float distance = (m.BingoField.transform.position - m.Aircraft.transform.position).magnitude;

            bool afterburner = m.Profile.Class == AirframeClass.FixedWing && m.Aircraft.GetInputs().throttle >= m.Profile.AfterburnerThrottle;
            bool bingo = m.Bingo.Update(m.Aircraft.GetFuelLevel(), distance, m.Profile.CruiseSpeed, step, afterburner);

            if (m.Bingo.JokerNow) Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Joker });
            if (!bingo) return false;
            Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Bingo });
            return true;
        }

        private void ReturnToReserve(WingMember m, string why)
        {
            if (m.Released) return;
            m.Released = true;
            m.Recovery?.Leave();
            m.Recovery = null;
            m.Ground?.Leave();
            Unlist(m);
            ReleasePad(m);
            if (m.Aircraft != null && !m.Aircraft.disabled) m.Aircraft.ReturnToInventory();
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} returned to the reserve: {why}");
        }

        private static Airbase NearestAirbase(Vector3 at)
        {
            Airbase best = null;
            float bestD = TouchdownFieldRadius;
            foreach (Airbase b in AllFields())
            {
                if (b == null || b.disabled) continue;
                float d = (b.transform.position - at).magnitude;
                if (d >= bestD) continue;
                bestD = d;
                best = b;
            }
            return best;
        }

        internal float AmmoFraction(WingMember m) => AmmoFraction(m.Aircraft, DoctrineFor(m).Weapons);

        internal static float AmmoFraction(Aircraft a, WeaponsPolicy weapons = WeaponsPolicy.Auto)
        {
            int total = 0, full = 0;
            if (a.weaponStations != null)
                foreach (WeaponStation w in a.weaponStations)
                    if (w != null && !w.Cargo && w.FullAmmo > 0 &&
                        (weapons == WeaponsPolicy.Auto || WeaponsFilter.AllowsStation(weapons, StoreOf(w.WeaponInfo), false, true)))
                    {
                        total += w.GetAmmoTotal();
                        full += w.FullAmmo;
                    }
            return full > 0 ? (float)total / full : 1f;
        }

        private static void Service(Aircraft a)
        {
            a.Refuel(a);
            if (a.weaponStations == null || a.weaponStations.Count == 0) return;
            var stations = new int[a.weaponStations.Count];
            bool any = false;
            for (int i = 0; i < stations.Length; i++)
            {
                WeaponStation w = a.weaponStations[i];
                stations[i] = w == null || w.Cargo ? 0 : Math.Max(0, w.FullAmmo - w.GetAmmoTotal());
                any |= stations[i] > 0;
            }
            if (any) a.RpcRearm(new RearmEventArgs { Rearmer = a, Stations = stations });
        }
    }
}
