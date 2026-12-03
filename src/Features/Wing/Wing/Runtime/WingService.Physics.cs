using System;
using System.Diagnostics;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Formation;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        private int failedFrames;

        // The native pilot and scene service can run in either order. The first
        // caller advances the wing. Each pilot consumes that snapshot at most once.
        private void PreparePhysicsStep(double time, float dt)
        {
            if (Wing == null || time == frameTime || dt <= 0f) return;
            bool gap = !double.IsNaN(frameTime) && (time < frameTime || time - frameTime > Math.Max(dt * 1.5f, SensorGapSeconds));
            frameTime = time;
            frameReady = false;
            missionTime += dt;
            long start = Stopwatch.GetTimestamp();
            try
            {
                if (gap)
                {
                    leaderSensor.Restart();
                    foreach (WingMember member in Members) member.Sensor.Restart();
                    Wing.ResetLeader();
                    for (int e = 1; e < wings.Length; e++) wings[e]?.ResetLeader();
                }
                Prune();
                TrackLeader();
                CaptureMembers(time, dt);
                try { SampleMembers(); } catch (Exception e) { StepFailed(WingStep.Condition, e); }
                StepPlanner(dt);
                if (Members.Count == 0)
                {
                    failedFrames = 0;
                    return;
                }
                FieldRegistry.Step(dt, this);

                try { SuperviseLandings(); } catch (Exception e) { StepFailed(WingStep.Landing, e); }
                try { SuperviseCombat(dt); } catch (Exception e) { StepFailed(WingStep.NativePilot, e); }
                try { DisciplineRadars(dt); } catch (Exception e) { StepFailed(WingStep.Radar, e); }

                AnchorSample anchor = SampleAnchor(dt);
                terrainElapsed += dt;
                if (terrainElapsed >= TerrainInterval)
                {
                    Probe(anchor, terrainElapsed);
                    terrainElapsed = 0f;
                }
                BuildFrames(anchor, dt);
                frameReady = true;
                failedFrames = 0;

                if (WingSettings.Instance.DevTools.Value && (traceClock += dt) >= GroundTraceSeconds)
                {
                    traceClock = 0f;
                    TraceGround();
                }
            }
            catch (Exception error)
            {
                StepFailed(WingStep.Formation, error);
                // A failed shared snapshot cannot drive any pilot. A transient fault
                // gets a fresh sample next step. Persistent faults return control.
                if (!frameReady && Members.Count > 0 && ++failedFrames >= 3)
                {
                    failedFrames = 0;
                    foreach (WingMember member in Members)
                    {
                        try { ReleaseControl(member, "formation data unavailable", returnGroundAircraft: false); }
                        catch (Exception releaseError) { WingLog.Logger.LogError($"[Wing] failed to hand back #{member.Number}: {releaseError}"); }
                    }
                }
            }
            finally { aiTicks += Stopwatch.GetTimestamp() - start; }
        }

        private void CaptureMembers(double time, float dt)
        {
            foreach (WingMember member in Members)
            {
                if (member.Released || !member.Alive) continue;
                try
                {
                    member.Last = member.Sensor.Read(member.Aircraft, dt);
                    member.SampledAt = time;
                }
                catch (Exception error)
                {
                    member.Sensor.Restart();
                    StepFailed(WingStep.Sensor, error);
                    if (member.Faults.Record(missionTime)) Release(member, "aircraft sensors unavailable");
                }
            }
        }

        public static float GearUpHeight = 20f;

        public static float SensorGapSeconds = 0.1f;

        public void StepMember(WingMember m)
        {
            if (Wing == null || m.Released) return;
            double time = Time.fixedTimeAsDouble;
            float dt = Time.fixedDeltaTime;
            PreparePhysicsStep(time, dt);
            if (!frameReady || m.SampledAt != time || m.DrivenAt == time || m.Released ||
                m.Pilot == null || !ReferenceEquals(m.Pilot.currentState, m.State)) return;
            m.DrivenAt = time;
            long start = Stopwatch.GetTimestamp();
            try
            {
                WingFrame frame = FrameOf(m);

                bool framed = frame != null && m.Brain.Slot >= 0 && m.Brain.Slot < frame.Count;
                if (framed && (m.Recovery != null || m.ReserveNow) && StepRecovery(m, frame, dt)) return;
                if (m.OnGround)
                {
                    StepGround(m, dt);
                    return;
                }
                if (!framed) return;
                if (StepSettle(m, frame, dt)) return;
                m.NoFbwSeconds = m.Last.FbwActive ? 0f : m.NoFbwSeconds + dt;
                if (m.NoFbwSeconds >= NoFbwReleaseSeconds)
                {
                    Release(m, "no fly-by-wire (too slow or on the ground)");
                    return;
                }
                if (m.Recovery == null && !m.HasPendingRecovery) CheckBingo(m, dt);
                SenseThreat(m);
                ControlOutput o = m.Brain.Step(frame, m.Last, m.Profile, missionTime, dt, Events);
                ControlWriter.Fly(m.Aircraft, o, m.Profile.Class);
                Trigger(m.Aircraft, m.Brain.Mind.Current == BehaviourId.Defend && m.Brain.LastDefence.Countermeasures);
                FireFromSlot(m, dt);
            }
            catch (Exception e)
            {
                if (m.OnGround)
                {
                    ControlWriter.Fly(m.Aircraft, new ControlOutput { Brake = 1f }, m.Profile.Class);
                    if (!m.Faults.Record(missionTime))
                    {
                        WingLog.Verbose($"[Wing] #{m.Number} ground step failed: {e.Message}");
                        return;
                    }
                    WingLog.Logger.LogError($"[Wing] #{m.Number} failed three times in 10 s on the ground; releasing it: {e}");
                    Release(m, null);
                    return;
                }
                if (m.Faults.Record(missionTime))
                {
                    WingLog.Logger.LogError($"[Wing] #{m.Number} failed three times in 10 s; handing it to the game's AI: {e}");
                    Release(m, null);
                }
                else WingLog.Verbose($"[Wing] #{m.Number} step failed: {e.Message}");
            }
            finally
            {
                aiTicks += Stopwatch.GetTimestamp() - start;
            }
        }

        private void StepGround(WingMember m, float dt)
        {
            m.NoFbwSeconds = 0f;

            WingFrame f = FrameOf(m);
            int slot = m.Brain.Slot;
            if (f != null && slot >= 0 && slot < f.Count)
                m.Ground.SetAir(new LimitContext
                {
                    FloorY = f.HasNearFloor[slot] ? f.NearFloorY[slot] : f.FloorY, NearFloorY = f.NearFloorY[slot], CollisionBias = f.Bias[slot],
                });
            ControlOutput o = m.Ground.Step(m.Last, m.Profile, m.Brain.Pipeline, missionTime, dt, Events, m.Seat);
            m.GroundOutput = o;
            ControlWriter.Fly(m.Aircraft, o, m.Profile.Class);
            LogLongStop(m);
            TraceRoll(m);
            if (m.Ground.TakeRelocation(out WingPose to)) SafeRelocate.Move(m.Aircraft, to);
            if (m.Ground.Phase == GroundPhase.Aborted)
            {
                Release(m, "could not take off");
                return;
            }
            if (m.Recovery != null)
            {
                StepRecoveryGround(m);
                if (m.Released) return;
            }
            bool climbing = m.Ground.Phase == GroundPhase.ClimbOut || m.Ground.Done;
            if (climbing && m.Last.RadarAlt > GearUpHeight && m.Aircraft.gearState != LandingGear.GearState.LockedRetracted)
                m.Aircraft.SetGear(false);
            if (!m.Ground.Done) return;
            m.Brain.Track(m.Last, o, m.Profile);
            m.Brain.FormUp(missionTime, Events);
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} airborne from the field; rejoining");
            AirborneAfterGround(m);
        }
    }
}
