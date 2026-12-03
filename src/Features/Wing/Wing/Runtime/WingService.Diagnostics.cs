using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Ground;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        public static float LongStopSeconds = 15f;

        private void TraceRoll(WingMember m)
        {
            if (m.Ground.Phase != GroundPhase.Roll || missionTime < m.RollTraceAt) return;
            m.RollTraceAt = missionTime + 1f;
            m.Ground.RunwayError(m.Last.Pos, m.Last.Fwd, out float heading, out float lateral);
            var inputs = m.Aircraft.GetInputs();
            WingLog.Verbose($"[Ground] roll t={missionTime:0.0} #{m.Number} v {m.Last.Speed:0.0} heading {heading:0.0} off centreline {lateral:0.0} m, " +
                                  $"yaw {inputs.yaw:0.00} pitch {inputs.pitch:0.00} throttle {m.Last.Throttle:0.00} brake {inputs.brake:0.00}, " +
                                  $"radar {m.Last.RadarAlt:0.0}, bank {m.Last.BankDeg:0.0}, yaw rate {m.Last.R * 57.2958f:0.0} deg/s");
        }

        private void LogLongStop(WingMember m)
        {
            GroundPhase phase = m.Ground.Phase;
            bool taxiing = phase == GroundPhase.TaxiOut || phase == GroundPhase.HoldShort || phase == GroundPhase.TaxiIn ||
                phase == GroundPhase.LineUp || phase == GroundPhase.Roll;
            if (!taxiing || m.Last.Speed > 0.5f)
            {
                m.StoppedSince = float.NaN;
                m.StopLogged = false;
                return;
            }
            if (float.IsNaN(m.StoppedSince)) m.StoppedSince = missionTime;
            if (m.StopLogged || missionTime - m.StoppedSince < LongStopSeconds) return;
            m.StopLogged = true;
            WingLog.Verbose($"[Ground] #{m.Number} stopped {LongStopSeconds:0} s in {phase} at ({m.Last.Pos.X:0}, {m.Last.Pos.Z:0}): " +
                                  $"{m.Ground.Stop}{(m.Ground.StopWho >= 0 ? " (member " + NumberOf(m.Ground.StopWho) + ")" : "")}; " +
                                  $"command {m.Ground.LastCommand.Speed:0.0} m/s{(m.Ground.LastCommand.Stop ? " stop" : "")} curvature {m.Ground.LastCommand.Curvature:0.000}/m, " +
                                  $"yaw {m.Aircraft.GetInputs().yaw:0.00}, " +
                                  $"{m.Ground.StopDistance:0} m to the stop, throttle {m.Last.Throttle:0.00}, brake {m.Aircraft.GetInputs().brake:0.00}, " +
                                  $"radar {m.Last.RadarAlt:0.0}, pitch {m.Last.PitchDeg:0.0}, bank {m.Last.BankDeg:0.0}, gear {m.Aircraft.gearState}; " +
                                  StopDiagnostics(m.Aircraft));
        }

        private static string StopDiagnostics(Aircraft a)
        {
            float thrust = 0f, max = 0f, rpm = -1f, thrustN = 0f, maxN = 0f;
            int n = 0;

            if (a.engineStates != null) foreach (IEngine e in a.engineStates)
            {
                if (e == null) continue;
                if (e is IPowerSource ps) { thrust += ps.GetPower(); max += ps.GetMaxPower(); }
                thrustN += e.GetThrust(); maxN += e.GetMaxThrust();

                if (rpm < 0f) rpm = e.GetRPMRatio();
                n++;
            }
            string etype = "none";
            if (a.engineStates != null) foreach (IEngine e in a.engineStates) { if (e != null) { etype = e.GetType().Name; break; } }
            float fuel = 0f, cap = 0f; int tanks = 0;
            if (a.GetFuelTanks() != null) foreach (FuelTank t in a.GetFuelTanks()) { if (t == null) continue; tanks++; fuel += t.fuelMass; cap += t.GetCapacity(); }
            int gears = 0, gearsOff = 0;
            if (a.partLookup != null) foreach (UnitPart part in a.partLookup)
            {
                if (part == null) continue;
                LandingGear lg = part.GetComponentInChildren<LandingGear>();
                if (lg == null) continue;
                gears++;
                if (!lg.enabled) gearsOff++;
            }
            Rigidbody rb = a.rb;
            Pilot p = AircraftReadout.PrimaryPilot(a);
            ControlInputs i = a.GetInputs();
            return $"engines {n} power {thrust:0} of {max:0} rpm {rpm:0.00}; body kinematic {(rb != null && rb.isKinematic)} sleeping {(rb != null && rb.IsSleeping())} " +
                   $"v {(rb != null ? rb.velocity.magnitude : -1f):0.00} m/s mass {(rb != null ? rb.mass : -1f):0}; state {(p != null ? p.GetCurrentState() : "none")}; " +
                   $"inputs {i} etype {etype} fuel {fuel:0}/{cap:0} tanks {tanks} ign {a.Ignition} thr {thrustN:0}/{maxN:0}N gears {gears}({gearsOff} off)";
        }

        public static float GroundTraceSeconds = 10f;
        private float traceClock;
        private readonly HashSet<FieldTraffic> traced = new HashSet<FieldTraffic>();

        private void TraceGround()
        {
            traced.Clear();
            foreach (WingMember m in Members)
            {
                if (m.Released) continue;
                if (!m.OnGround)
                {
                    RecoveryPilot r = m.Recovery;
                    if (r != null && (r.Phase == RecoveryPhase.Approach || r.Phase == RecoveryPhase.Landing))
                    {
                        Vec3 pos = m.Aircraft.GlobalPosition().ToVec3();
                        Vec3 point = r.ApproachPoint(m.Last);
                        WingLog.Logger.LogInfo($"[Recovery] trace t={missionTime:0} #{m.Number} {r.Phase} to {r.Field.Field.Name}: " +
                                              $"{(point - pos).Horizontal.Length:0} m from the approach point, alt {pos.Y:0} " +
                                              $"(point {point.Y:0}), radar {m.Aircraft.radarAlt:0}, v {m.Aircraft.speed:0}, holding {r.Holding}, " +
                                              $"tries {r.FailedLandings}, state {(m.Pilot != null ? m.Pilot.currentState : null)?.GetType().Name ?? "none"} " +
                                              $"{NativeLandingBridge.Mode(m.Pilot)}");
                    }
                    else if (r == null && m.Profile.Class != AirframeClass.FixedWing && (object)m.Aircraft != null)

                        WingLog.Logger.LogInfo($"[Wing] rotor trace t={missionTime:0} #{m.Number} {m.Brain.Mind.Current} alt {m.Last.Pos.Y:0} radar " +
                                              $"{m.Last.RadarAlt:0} vy {m.Last.Vel.Y:0.0} tas {m.Last.Tas:0} rpm {m.Last.RotorRpm:0.000} collective " +
                                              $"{m.Aircraft.GetInputs().throttle:0.00}{Vertical(m)}");
                    continue;
                }
                GroundPilot g = m.Ground;
                WingLog.Logger.LogInfo($"[Ground] trace t={missionTime:0} #{m.Number} id {m.Id} {g.Phase} stop={g.Stop}" +
                                      $"{(g.StopWho >= 0 ? " (" + NumberOf(g.StopWho) + ")" : "")} at ({m.Last.Pos.X:0}, {m.Last.Pos.Z:0}) " +
                                      $"v {m.Last.Speed:0.0} alt {m.Last.RadarAlt:0.0} throttle {m.GroundOutput.Throttle:0.00} brake {m.GroundOutput.Brake:0.0}" +
                                      (m.Profile.Class != AirframeClass.FixedWing
                                          ? $" rpm {m.Last.RotorRpm:0.00} roof {g.RoofOverhead} exited {g.ExitedHangar}{Vertical(m)}" : ""));
                if (traced.Add(g.Field)) WingLog.Logger.LogInfo($"[Ground] trace {g.Field.Field.Name}: {g.Field.Describe()}");
            }
        }

        private static string Vertical(WingMember m)
        {
            RotaryController c = m.Brain.Pipeline is TiltwingPipeline tw ? tw.Rotary.Controller
                : m.Brain.Pipeline is RotaryPipeline rp ? rp.Controller : null;
            string mode = m.Brain.Pipeline is TiltwingPipeline t ? " " + t.Mode.ToString().ToLowerInvariant() : "";
            string tilt = "";
            TiltWingController nacelles = m.Profile.Class == AirframeClass.Tiltwing ? m.Aircraft.GetComponentInChildren<TiltWingController>() : null;
            if (nacelles != null) tilt = $" nacelles {nacelles.GetWingAngle():0.00} of {nacelles.GetLowerAngleLimit():0.00}..{nacelles.GetUpperAngleLimit():0.00}";
            return c == null ? mode + tilt : $"{mode} trim {c.Trim:0.00} hover {m.Profile.HoverCollective:0.00} ceiling {c.CollectiveCeiling:0.00}{tilt}";
        }

        private string NumberOf(int id)
        {
            foreach (WingMember x in Members)
                if (x.Id == id) return "#" + x.Number;
            return "id " + id;
        }

        private void LogEvents()
        {
            long fresh = Math.Min(Events.Total - eventsLogged, Events.Count);
            for (int i = Events.Count - (int)fresh; i < Events.Count; i++)
            {
                WingEvent e = Events[i];
                if (e.Kind >= WingEventKind.TaskStarted && e.Kind <= WingEventKind.WaypointReached)
                {
                    string task = string.Format(CultureInfo.InvariantCulture, "[Wing] t={0:0.0} task {1} {2} ({3})", e.Time, e.Task, e.Kind, e.Reason);
                    if (e.Kind == WingEventKind.TaskFailed) WingLog.Logger.LogInfo(task);
                    else WingLog.Verbose(task);
                    continue;
                }
                bool notable = e.Kind == WingEventKind.MemberLost || e.Kind == WingEventKind.DepartureAborted || e.Kind == WingEventKind.LandingFailed;
                if (notable || WingSettings.Instance.VerboseLogging.Value)
                    WingLog.Logger.LogInfo(string.Format(CultureInfo.InvariantCulture, "[Wing] t={0:0.0} #{1} {2} {3}->{4} ({5})",
                        e.Time, e.Member + 2, e.Kind, e.From, e.To, e.Reason));
            }
            eventsLogged = Events.Total;
        }
    }
}
