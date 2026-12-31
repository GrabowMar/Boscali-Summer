using System;
using System.Collections.Generic;
using System.Reflection;
using NuclearOption.Jobs;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Server-authoritative <see cref="GroundVehicle"/> driver integrated directly into Nuclear Option 0.35's
/// Burst Job pipeline (<c>GroundVehicle.UpdateJobFields</c> / <c>ApplyJobFields</c>) so vanilla suspension,
/// tracks/wheels, engine audio, dust, and flood-kill stay 100% stock while AI driving and sidecar UniTask AIs
/// (<c>MobileArtilleryAI</c>, <c>RearmVehicleAI</c>, <c>Repairer</c>, <c>WreckCollector</c>) are cleanly paused.
/// </summary>
internal sealed class GroundVehicleDriver
{
    internal sealed class Session
    {
        public GroundVehicle Vehicle;
        public GroundDriveConfig Config;
        public GroundDriveState DriveState;
        public GroundDriveOutput LastOutput;
        public SurfaceControlInput Input;
        public bool OrigMobile;
        public bool OrigHoldPosition;
        public bool OrigHoldByPlayer;
        public bool OrigAnchored;
        public bool OrigCommandedDestination;
        public bool OrigNavigateToObjectives;
        public bool HasDeployableParts;
        public bool DeployedByPlayer;
        public bool HandbrakeHeld;
        public bool PendingCruiseToggle;
        public float PendingCruiseStep;
        public bool HasOrigSuspensionTravel;
        public float OrigSuspensionTravel;
        public MobileArtilleryAI ArtilleryAi;
        public float ArtilleryPausedAt;
        public bool ArtilleryWasRearming;
        public bool OrigDeployed;
    }

    private struct PendingRestore
    {
        public bool Mobile;
        public bool HasSuspension;
        public float SuspensionTravel;
    }

    private struct PendingArtilleryRestart
    {
        public GroundVehicle Vehicle;
        public MobileArtilleryAI Ai;
        public float RestartAt;
    }

    private readonly Dictionary<uint, Session> sessions = new Dictionary<uint, Session>(16);
    private readonly Dictionary<uint, PendingRestore> pendingMobileRestores = new Dictionary<uint, PendingRestore>(8);
    private readonly List<PendingArtilleryRestart> pendingArtilleryRestarts = new List<PendingArtilleryRestart>(4);
    private readonly List<uint> scratchDead = new List<uint>(8);
    private bool internalVehicleCall;

    public bool IsInternalCall => internalVehicleCall;
    public int ActiveCount => sessions.Count;

    public void CopyControlledUnitIds(List<uint> into)
    {
        if (into == null) return;
        foreach (uint id in sessions.Keys) into.Add(id);
    }

    public bool IsControlled(GroundVehicle vehicle) =>
        vehicle != null && vehicle.persistentID.IsValid && sessions.ContainsKey(vehicle.persistentID.Id);

    public bool IsControlledId(uint unitId) => unitId != 0u && sessions.ContainsKey(unitId);

    public bool TryGetSession(uint unitId, out Session session) => sessions.TryGetValue(unitId, out session);

    private static readonly object PausedArtilleryState =
        GameRefs.UnitControlRefs.MobileArtilleryAiStateType != null
            ? Enum.ToObject(GameRefs.UnitControlRefs.MobileArtilleryAiStateType, 99)
            : null;

    public static bool IsStaticTrailerOrEmplacement(GroundVehicle vehicle)
    {
        if (vehicle == null) return true;
        return GameRefs.GroundRefs.VehicleMobileRef != null && !GameRefs.GroundRefs.VehicleMobileRef(vehicle);
    }

    public bool Begin(GroundVehicle vehicle)
    {
        if (vehicle == null || vehicle.disabled || !vehicle.persistentID.IsValid || vehicle.IsSlung())
            return false;

        uint unitId = vehicle.persistentID.Id;
        pendingMobileRestores.Remove(unitId);
        RemovePendingArtilleryRestart(vehicle);
        if (sessions.ContainsKey(unitId))
            return true;

        bool origMobile = GameRefs.GroundRefs.VehicleMobileRef == null || GameRefs.GroundRefs.VehicleMobileRef(vehicle);
        bool origHold = vehicle.NetworkholdPosition;
        bool origHoldByPlayer = vehicle.GetHoldOrderedByPlayer();
        bool origAnchored = GameRefs.UnitControlRefs.GroundVehicleAnchoredRef != null &&
            GameRefs.UnitControlRefs.GroundVehicleAnchoredRef(vehicle);
        bool origCommanded = GameRefs.UnitControlRefs.GroundVehicleCommandedDestinationRef != null &&
            GameRefs.UnitControlRefs.GroundVehicleCommandedDestinationRef(vehicle);
        bool origNavObj = GameRefs.UnitControlRefs.GroundVehicleNavigateToObjectivesRef == null ||
            GameRefs.UnitControlRefs.GroundVehicleNavigateToObjectivesRef(vehicle);

        float onRoadKmh = GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOnroadRef != null
            ? GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOnroadRef(vehicle)
            : 65f;
        float offRoadKmh = GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOffroadRef != null
            ? GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOffroadRef(vehicle)
            : 42f;
        bool isTracked = GameRefs.GroundPathingRefs.GroundVehicleTracksRef != null &&
            GameRefs.GroundPathingRefs.GroundVehicleTracksRef(vehicle) != null;
        GameObject[] wheels = GameRefs.GroundPathingRefs.GroundVehicleWheelsRef != null
            ? GameRefs.GroundPathingRefs.GroundVehicleWheelsRef(vehicle)
            : null;
        string key = vehicle.definition != null ? vehicle.definition.jsonKey : null;
        bool isWalker = key == "BS_MW9Zubr" || key == "BS_QP4Karakurt" || key == "BS_EX3Rys";
        bool pivotCapable = isTracked || isWalker || wheels == null || wheels.Length == 0;

        Array deployables = GameRefs.GroundRefs.VehicleDeployablePartsGetter != null
            ? GameRefs.GroundRefs.VehicleDeployablePartsGetter(vehicle)
            : null;
        bool hasFunctionalDeployables = HasFunctionalDeployable(deployables) ||
            vehicle.GetComponentInChildren<FireControl>(true) != null;
        bool hasDeployables = (deployables != null && deployables.Length > 0) || hasFunctionalDeployables;

        var session = new Session
        {
            Vehicle = vehicle,
            Config = key == "BS_AT86Bulwark" ? GroundDriveConfig.RailDefault(onRoadKmh, offRoadKmh)
                : pivotCapable ? GroundDriveConfig.TrackedDefault(onRoadKmh, offRoadKmh)
                : GroundDriveConfig.WheeledDefault(onRoadKmh, offRoadKmh),
            OrigMobile = origMobile,
            OrigHoldPosition = origHold,
            OrigHoldByPlayer = origHoldByPlayer,
            OrigAnchored = origAnchored,
            OrigCommandedDestination = origCommanded,
            OrigNavigateToObjectives = origNavObj,
            HasDeployableParts = hasDeployables,
            DeployedByPlayer = !origMobile || (hasFunctionalDeployables && vehicle.NetworknetworkStationary && origAnchored),
        };
        session.OrigDeployed = session.DeployedByPlayer;
        session.DriveState.Reset();

        // Pause MobileArtilleryAI cleanly if present (MonoBehaviour.enabled=false does NOT stop running UniTasks!)
        if (vehicle.TryGetComponent(out MobileArtilleryAI artyAi) && artyAi != null)
        {
            session.ArtilleryAi = artyAi;
            session.ArtilleryPausedAt = Time.unscaledTime;
            if (GameRefs.UnitControlRefs.MobileArtilleryCurrentState != null && PausedArtilleryState != null)
            {
                try
                {
                    session.ArtilleryWasRearming =
                        GameRefs.UnitControlRefs.MobileArtilleryCurrentState.GetValue(artyAi)?.ToString() == "Rearm";
                    GameRefs.UnitControlRefs.MobileArtilleryCurrentState.SetValue(artyAi, PausedArtilleryState);
                }
                catch (Exception ex)
                {
                    ModLog.WarnOnce("UnitControl.PauseMobileArtilleryAi", ex);
                }
            }
        }

        sessions[unitId] = session;

        // Wake vehicle physics on server when mobile and not explicitly parked/deployed
        if (vehicle.LocalSim && origMobile && !session.DeployedByPlayer)
        {
            PrepareForDriving(vehicle);
        }

        // Unstow turrets on mobile artillery / parked vehicles so player can immediately aim
        if (vehicle.LocalSim)
        {
            internalVehicleCall = true;
            try { vehicle.StowTurrets(false); }
            catch (Exception ex) { ModLog.WarnOnce("UnitControl.UnstowOnEnter", ex); }
            finally { internalVehicleCall = false; }
        }

        return true;
    }

    public void UpdateInput(uint unitId, in SurfaceControlInput input, bool handbrakeHeld, bool cruiseTogglePressed, float cruiseStepDelta)
    {
        if (!sessions.TryGetValue(unitId, out Session s)) return;
        s.Input = input;
        s.HandbrakeHeld = handbrakeHeld || input.Brake > 0.5f;
        if (cruiseTogglePressed) s.PendingCruiseToggle = true;
        s.PendingCruiseStep += cruiseStepDelta;

        // Auto-undeploy if player presses drive throttle on a mobile vehicle? Keep explicit deploy lock for safety!
    }

    public bool TryToggleDeploy(uint unitId, out bool nowDeployed, out string statusMessage)
    {
        nowDeployed = false;
        statusMessage = string.Empty;

        if (!sessions.TryGetValue(unitId, out Session s) || s.Vehicle == null || s.Vehicle.disabled)
            return false;

        if (!s.OrigMobile)
        {
            nowDeployed = true;
            statusMessage = "STATIC EMPLACEMENT";
            return false;
        }

        if (!s.HasDeployableParts)
        {
            statusMessage = "NO DEPLOYABLE SYSTEMS";
            return false;
        }

        GroundVehicle v = s.Vehicle;
        if (!s.DeployedByPlayer && Mathf.Abs(v.speed) > 1.5f)
        {
            statusMessage = "STOP VEHICLE TO DEPLOY";
            return false;
        }

        s.DeployedByPlayer = !s.DeployedByPlayer;
        nowDeployed = s.DeployedByPlayer;

        if (v.LocalSim)
        {
            ApplyDeployStateServer(v, s.DeployedByPlayer);
        }

        statusMessage = s.DeployedByPlayer ? "DEPLOYED" : "STOWED — READY TO MOVE";
        return true;
    }

    public void End(uint unitId)
    {
        if (!sessions.TryGetValue(unitId, out Session s))
            return;

        sessions.Remove(unitId);

        GroundVehicle v = s.Vehicle;
        if (v == null || v.disabled)
            return;

        if (v.LocalSim)
        {
            try
            {
                // Restore JobFields.mobile safely — if jobs are currently running, defer to next UpdateJobFields postfix
                // (vanilla UpdateJobFields does NOT copy this.mobile into fields.mobile!)
                if (v.JobFields.IsCreated && !Ptr<GroundVehicleFields>.JobRunningSafety)
                {
                    ref GroundVehicleFields fields = ref v.JobFields.Ref();
                    fields.mobile = s.OrigMobile;
                    RestoreAcceleration(ref fields, v);
                    if (s.HasOrigSuspensionTravel)
                        fields.suspensionTravel = s.OrigSuspensionTravel;
                    fields.inputs.throttle = 0f;
                    fields.inputs.steering = 0f;
                    fields.inputs.brake = 1f;
                }
                else
                {
                    pendingMobileRestores[unitId] = new PendingRestore
                    {
                        Mobile = s.OrigMobile,
                        HasSuspension = s.HasOrigSuspensionTravel,
                        SuspensionTravel = s.OrigSuspensionTravel,
                    };
                }

                // What the player deployed is stowed again: an anchored vehicle would never move for the AI.
                bool anchored = !s.OrigMobile || (s.OrigDeployed && s.DeployedByPlayer);
                if (s.DeployedByPlayer && !anchored) ApplyDeployStateServer(v, false);
                if (GameRefs.UnitControlRefs.GroundVehicleAnchoredRef != null)
                    GameRefs.UnitControlRefs.GroundVehicleAnchoredRef(v) = anchored;
                if (!anchored && GameRefs.UnitControlRefs.GroundVehicleResetStationaryRef != null)
                    GameRefs.UnitControlRefs.GroundVehicleResetStationaryRef(v) = true;
                if (GameRefs.UnitControlRefs.GroundVehicleCommandedDestinationRef != null)
                    GameRefs.UnitControlRefs.GroundVehicleCommandedDestinationRef(v) = false;
                if (GameRefs.UnitControlRefs.GroundVehicleNavigateToObjectivesRef != null)
                    GameRefs.UnitControlRefs.GroundVehicleNavigateToObjectivesRef(v) = s.OrigNavigateToObjectives;

                if (GameRefs.GroundPathingRefs.GroundVehiclePathfinderRef != null)
                {
                    PathfindingAgent pf = GameRefs.GroundPathingRefs.GroundVehiclePathfinderRef(v);
                    if (pf != null) pf.ClearDestination();
                }

                // A vehicle that was told to stay, stays where the player leaves it.
                if (s.OrigHoldPosition) v.SetHoldPosition(true, s.OrigHoldByPlayer);

                // The game's rearm loop ignores the pause and goes on to search for targets itself: a restart would double it.
                if (s.ArtilleryWasRearming)
                {
                    FieldInfo state = GameRefs.UnitControlRefs.MobileArtilleryCurrentState;
                    if (Equals(state.GetValue(s.ArtilleryAi), PausedArtilleryState))
                        state.SetValue(s.ArtilleryAi, Enum.Parse(GameRefs.UnitControlRefs.MobileArtilleryAiStateType, "Rearm"));
                }
                // Restart MobileArtilleryAI only after its max 10s wait expires so we never duplicate running UniTasks
                else if (s.ArtilleryAi != null && GameRefs.UnitControlRefs.MobileArtilleryTargetSearchFn != null)
                {
                    float restartAt = s.ArtilleryPausedAt + 10.5f;
                    if (Time.unscaledTime >= restartAt)
                    {
                        _ = GameRefs.UnitControlRefs.MobileArtilleryTargetSearchFn(s.ArtilleryAi);
                    }
                    else
                    {
                        RemovePendingArtilleryRestart(v);
                        pendingArtilleryRestarts.Add(new PendingArtilleryRestart
                        {
                            Vehicle = v,
                            Ai = s.ArtilleryAi,
                            RestartAt = restartAt,
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("UnitControl.GroundDriverEnd", ex);
            }
        }
    }

    /// <summary>
    /// Called from <c>GroundVehicle.UpdateJobFields</c> postfix (guaranteed main-thread pre-job window before
    /// <c>JobRunningSafety</c> is raised). Writes verified 0.35 Burst inputs directly into native job memory.
    /// </summary>
    public void OnUpdateJobFieldsPostfix(GroundVehicle vehicle)
    {
        if (vehicle == null || !vehicle.persistentID.IsValid)
            return;

        uint rawId = vehicle.persistentID.Id;
        if (pendingMobileRestores.TryGetValue(rawId, out PendingRestore restore))
        {
            pendingMobileRestores.Remove(rawId);
            if (!vehicle.disabled && vehicle.JobFields.IsCreated && !sessions.ContainsKey(rawId))
            {
                ref GroundVehicleFields restoreFields = ref vehicle.JobFields.Ref();
                restoreFields.mobile = restore.Mobile;
                RestoreAcceleration(ref restoreFields, vehicle);
                if (restore.HasSuspension)
                    restoreFields.suspensionTravel = restore.SuspensionTravel;
                restoreFields.inputs.throttle = 0f;
                restoreFields.inputs.steering = 0f;
                restoreFields.inputs.brake = 1f;
            }
        }

        if (!sessions.TryGetValue(rawId, out Session s))
            return;

        if (vehicle.disabled || !vehicle.JobFields.IsCreated)
            return;

        // The game stops smoothing a vehicle between physics steps once it parks, and never starts again: it would judder on screen.
        if (vehicle.rb != null && !vehicle.rb.isKinematic && vehicle.rb.interpolation == RigidbodyInterpolation.None)
            vehicle.rb.interpolation = RigidbodyInterpolation.Interpolate;

        ref GroundVehicleFields fields = ref vehicle.JobFields.Ref();
        if (!s.HasOrigSuspensionTravel)
        {
            s.OrigSuspensionTravel = fields.suspensionTravel;
            s.HasOrigSuspensionTravel = true;
        }

        // Suppress Math1.Inputs() AI completely while keeping suspension, dust, wheel/track visuals & flood kill 100% vanilla!
        fields.mobile = false;

        if (Ex3ControlState.TryGetDriveOverride(rawId, out Ex3DriveOverride ex3Ov))
        {
            fields.suspensionTravel = ex3Ov.ClearSuspensionRay ? 0f : s.OrigSuspensionTravel;

            if (ex3Ov.ForceWake && vehicle.rb != null && vehicle.rb.isKinematic)
                PrepareForDriving(vehicle);

            if (ex3Ov.SuppressStationarySleep)
            {
                fields.stationaryTime = 0f;
                fields.stationary = false;
                if (GameRefs.UnitControlRefs.GroundVehicleAnchoredRef != null)
                    GameRefs.UnitControlRefs.GroundVehicleAnchoredRef(vehicle) = false;
            }

            if (ex3Ov.SuppressGroundDrive)
            {
                WritePedals(ref fields, vehicle, 0f, 0f, 0f);
                fields.inputs.steering = 0f;
                s.LastOutput = new GroundDriveOutput(0f, 0f, 0f, false, false, false, 0f);
                s.PendingCruiseToggle = false;
                s.PendingCruiseStep = 0f;
                return;
            }
        }
        else
        {
            fields.suspensionTravel = s.OrigSuspensionTravel;
        }

        if (!s.OrigMobile || s.DeployedByPlayer)
        {
            WritePedals(ref fields, vehicle, 0f, 1f, 0f);
            fields.inputs.steering = 0f;
            s.LastOutput = new GroundDriveOutput(0f, 1f, 0f, false, false, false, 0f);
            s.PendingCruiseToggle = false;
            s.PendingCruiseStep = 0f;
            return;
        }

        float forwardSpeed = vehicle.rb != null
            ? Vector3.Dot(vehicle.rb.linearVelocity, vehicle.transform.forward)
            : vehicle.speed;
        float angVelY = vehicle.rb != null ? vehicle.rb.angularVelocity.y : fields.angularVelocity.y;
        bool onRoad = fields.sampleGroundResult.onPaved;

        bool cruiseToggle = s.PendingCruiseToggle;
        float cruiseStep = s.PendingCruiseStep;
        s.PendingCruiseToggle = false;
        s.PendingCruiseStep = 0f;

        GroundDriveOutput output = GroundDriveMath.Step(
            ref s.DriveState,
            in s.Config,
            s.Input.Throttle,
            s.Input.Steer,
            s.HandbrakeHeld,
            cruiseToggle,
            cruiseStep,
            forwardSpeed,
            angVelY,
            onRoad,
            Time.fixedDeltaTime);

        s.LastOutput = output;

        // Wake vehicle physics only when the player actually commands motion/steering (prevents fighting stationary deploy loops).
        if (output.WantsStationaryReset && vehicle.rb != null && vehicle.rb.isKinematic)
            PrepareForDriving(vehicle);

        // Write verified 0.35 Burst scale: throttle [-1, 1], brake [0, 1], steering [-0.5, +0.5] (+ = right)
        WritePedals(ref fields, vehicle, output.Throttle, output.Brake, forwardSpeed);
        fields.inputs.steering = output.Steering;

        if (output.WantsStationaryReset)
        {
            fields.stationaryTime = 0f;
            fields.stationary = false;
            if (GameRefs.UnitControlRefs.GroundVehicleAnchoredRef != null)
                GameRefs.UnitControlRefs.GroundVehicleAnchoredRef(vehicle) = false;
        }
    }

    private static void WritePedals(ref GroundVehicleFields fields, GroundVehicle vehicle, float throttle, float brake, float forwardSpeed)
    {
        fields.inputs.throttle = throttle;
        fields.inputs.brake = brake;
        if (GameRefs.GroundRefs.VehicleAccelerationRef == null) return;
        (fields.inputs.throttle, fields.acceleration) =
            GroundDriveMath.JobPedals(throttle, brake, forwardSpeed, GameRefs.GroundRefs.VehicleAccelerationRef(vehicle));
    }

    private static void RestoreAcceleration(ref GroundVehicleFields fields, GroundVehicle vehicle)
    {
        if (GameRefs.GroundRefs.VehicleAccelerationRef != null)
            fields.acceleration = GameRefs.GroundRefs.VehicleAccelerationRef(vehicle);
    }

    /// <summary>
    /// Called from <c>GroundVehicle.ApplyJobFields</c> postfix to apply smooth upright righting torque if overturned.
    /// </summary>
    public void OnApplyJobFieldsPostfix(GroundVehicle vehicle)
    {
        if (vehicle == null || vehicle.disabled || vehicle.rb == null || vehicle.rb.isKinematic || !vehicle.persistentID.IsValid)
            return;

        if (!sessions.TryGetValue(vehicle.persistentID.Id, out Session s) || !s.OrigMobile || s.DeployedByPlayer)
            return;

        if (Ex3ControlState.TryGetDriveOverride(vehicle.persistentID.Id, out Ex3DriveOverride ex3Ov) && ex3Ov.SkipUprightTorque)
            return;

        Vector3 up = vehicle.transform.up;
        Vector3 fwd = vehicle.transform.forward;
        Vector3 angVel = vehicle.rb.angularVelocity;

        GroundRightingOutput righting = GroundDriveMath.EvaluateRighting(
            new Vec3(up.x, up.y, up.z),
            new Vec3(fwd.x, fwd.y, fwd.z),
            new Vec3(angVel.x, angVel.y, angVel.z),
            Time.fixedDeltaTime,
            ref s.DriveState.OverturnedSeconds);

        if (righting.ShouldApplyRighting)
        {
            Vec3 t = righting.TorqueWorld;
            vehicle.rb.AddTorque(new Vector3(t.X, t.Y, t.Z), ForceMode.VelocityChange);
        }
    }

    public void PruneInvalid()
    {
        if (sessions.Count > 0)
        {
            scratchDead.Clear();
            foreach (KeyValuePair<uint, Session> kv in sessions)
            {
                GroundVehicle v = kv.Value.Vehicle;
                if (v == null || v.disabled || v.IsSlung())
                    scratchDead.Add(kv.Key);
            }
            for (int i = 0; i < scratchDead.Count; i++)
                End(scratchDead[i]);
        }

        if (pendingArtilleryRestarts.Count > 0 && GameRefs.UnitControlRefs.MobileArtilleryTargetSearchFn != null)
        {
            float now = Time.unscaledTime;
            for (int i = pendingArtilleryRestarts.Count - 1; i >= 0; i--)
            {
                PendingArtilleryRestart item = pendingArtilleryRestarts[i];
                if (item.Vehicle == null || item.Vehicle.disabled || item.Ai == null)
                {
                    pendingArtilleryRestarts.RemoveAt(i);
                    continue;
                }
                if (IsControlled(item.Vehicle))
                {
                    pendingArtilleryRestarts.RemoveAt(i);
                    continue;
                }
                if (now >= item.RestartAt)
                {
                    pendingArtilleryRestarts.RemoveAt(i);
                    try { _ = GameRefs.UnitControlRefs.MobileArtilleryTargetSearchFn(item.Ai); }
                    catch (Exception ex) { ModLog.WarnOnce("UnitControl.RestartMobileArtilleryAi", ex); }
                }
            }
        }
    }

    private void RemovePendingArtilleryRestart(GroundVehicle vehicle)
    {
        for (int i = pendingArtilleryRestarts.Count - 1; i >= 0; i--)
        {
            if (pendingArtilleryRestarts[i].Vehicle == vehicle)
                pendingArtilleryRestarts.RemoveAt(i);
        }
    }

    public void FillTelemetry(uint unitId, UnitHudSnapshot snap)
    {
        if (!sessions.TryGetValue(unitId, out Session s) || s.Vehicle == null)
            return;

        GroundVehicle v = s.Vehicle;
        float fwdSpeed = v.rb != null ? Vector3.Dot(v.rb.linearVelocity, v.transform.forward) : v.speed;
        snap.SpeedMps = fwdSpeed;
        snap.MaxSpeedMps = s.LastOutput.EffectiveMaxSpeedMps > 0.5f
            ? s.LastOutput.EffectiveMaxSpeedMps
            : s.Config.TopSpeedOnRoadKmh * GroundDriveMath.KmhToMps;
        snap.NormalizedThrottle = s.LastOutput.Throttle;
        snap.RudderNormalized = s.Input.Steer;
        snap.BrakeActive = s.HandbrakeHeld || s.LastOutput.BrakingToReverse;
        snap.CruiseControlActive = s.LastOutput.CruiseActive;
        snap.CanDeploy = s.OrigMobile && s.HasDeployableParts;
        snap.IsDeployed = s.DeployedByPlayer || !s.OrigMobile;
    }

    public void Clear()
    {
        scratchDead.Clear();
        foreach (uint id in sessions.Keys) scratchDead.Add(id);
        for (int i = 0; i < scratchDead.Count; i++) End(scratchDead[i]);
        sessions.Clear();
        pendingMobileRestores.Clear();
        pendingArtilleryRestarts.Clear();
        scratchDead.Clear();
    }

    private void PrepareForDriving(GroundVehicle vehicle)
    {
        if (GameRefs.UnitControlRefs.GroundVehicleAnchoredRef != null)
            GameRefs.UnitControlRefs.GroundVehicleAnchoredRef(vehicle) = false;
        if (GameRefs.UnitControlRefs.GroundVehicleResetStationaryRef != null)
            GameRefs.UnitControlRefs.GroundVehicleResetStationaryRef(vehicle) = true;
        if (GameRefs.UnitControlRefs.GroundVehicleCommandedDestinationRef != null)
            GameRefs.UnitControlRefs.GroundVehicleCommandedDestinationRef(vehicle) = false;

        if (vehicle.NetworkholdPosition)
            vehicle.SetHoldPosition(false);

        if (vehicle.NetworknetworkStationary)
            vehicle.NetworknetworkStationary = false;

        if (vehicle.rb != null && vehicle.rb.isKinematic)
            vehicle.rb.isKinematic = false;
    }

    private void ApplyDeployStateServer(GroundVehicle vehicle, bool deploy)
    {
        if (GameRefs.UnitControlRefs.GroundVehicleAnchoredRef != null)
            GameRefs.UnitControlRefs.GroundVehicleAnchoredRef(vehicle) = deploy;
        if (GameRefs.UnitControlRefs.GroundVehicleResetStationaryRef != null)
            GameRefs.UnitControlRefs.GroundVehicleResetStationaryRef(vehicle) = !deploy;

        if (deploy)
        {
            internalVehicleCall = true;
            try { vehicle.StopImmediately(); }
            catch (Exception ex) { ModLog.WarnOnce("UnitControl.DeployStop", ex); }
            finally { internalVehicleCall = false; }
        }

        bool stationaryChanged = vehicle.NetworknetworkStationary != deploy;
        vehicle.NetworknetworkStationary = deploy;

        try
        {
            if (vehicle.GetComponentInChildren<FireControl>(true) != null)
                vehicle.RpcDeployFireControl(deploy);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UnitControl.RpcDeployFireControl", ex);
        }

        // Changing NetworknetworkStationary already invokes OnStationaryChanged -> DeployParts; only invoke directly if unchanged.
        if (!stationaryChanged && GameRefs.UnitControlRefs.GroundVehicleDeployPartsFn != null)
        {
            try { _ = GameRefs.UnitControlRefs.GroundVehicleDeployPartsFn(vehicle, deploy); }
            catch (Exception ex) { ModLog.WarnOnce("UnitControl.DeployParts", ex); }
        }

        if (!deploy && vehicle.rb != null && vehicle.rb.isKinematic)
            vehicle.rb.isKinematic = false;
    }

    private static bool HasFunctionalDeployable(Array deployables)
    {
        if (deployables == null || deployables.Length == 0) return false;
        for (int i = 0; i < deployables.Length; i++)
        {
            object part = deployables.GetValue(i);
            if (part == null) continue;
            if (GameRefs.GroundRefs.DeployRadar != null &&
                GameRefs.GroundRefs.DeployRadar.GetValue(part) is Radar r && r != null)
                return true;
            if (GameRefs.GroundRefs.DeployTurret != null &&
                GameRefs.GroundRefs.DeployTurret.GetValue(part) is Turret t && t != null)
                return true;
        }
        return false;
    }
}
