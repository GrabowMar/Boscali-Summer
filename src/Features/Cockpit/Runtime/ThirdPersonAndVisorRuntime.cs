using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static class ThirdPersonWeaponProjection
{
    /// <summary>The active weapon state's hint ("OUT OF RANGE", "SHOOT"...), or null.</summary>
    public static TextMeshProUGUI Hint(CombatHUD hud) => hud == null ? null : hud.weaponState switch
    {
        HUDBoresightState s => s.hint,
        HUDMissileState s => s.hint,
        HUDLaserGuidedState s => s.hint,
        HUDTurretState s => s.hint,
        _ => null
    };
}

internal sealed class VisorSwayDriver
{
    private VisorSway sway;
    private Quaternion last;
    private bool have;

    public float X => sway.X;
    public float Y => sway.Y;

    public void Tick(float dt, bool on)
    {
        CameraStateManager state = on ? SceneSingleton<CameraStateManager>.i : null;
        Camera camera = state != null && state.currentState == state.cockpitState ? state.mainCamera : null;
        if (camera == null) { Reset(); return; }
        Quaternion now = camera.transform.localRotation;
        if (!have) { have = true; last = now; sway.Reset(); return; }
        Quaternion turn = Quaternion.Inverse(last) * now;
        last = now;

        float s = (turn.w < 0f ? -2f : 2f) * Mathf.Rad2Deg;
        sway.Step(dt, turn.y * s, -turn.x * s);
    }

    public void Reset()
    {
        have = false;
        sway.Reset();
    }
}

internal sealed class WingviewCameraState
{
    private Aircraft ownship;
    private CameraBaseState state;

    private bool hasEye;
    private Vec3 smoothedEye;
    private bool hasRotation;
    private Quaternion smoothedRotation;

    private bool hasPrevYaw;
    private float prevYawDeg;
    private float smoothedYawRate;
    private bool hasTerrainFraction;
    private float smoothedTerrainFraction = 1f;

    private const float DistanceScale = 1.7f;
    private const float VanillaRestTilt = 20f;
    private float idleTimer;
    private bool hasLastView;
    private float lastPan, lastTilt;

    public void Reset()
    {
        ownship = null;
        state = null;
        hasEye = false;
        hasRotation = false;
        hasPrevYaw = false;
        smoothedYawRate = 0f;
        hasTerrainFraction = false;
        smoothedTerrainFraction = 1f;
        idleTimer = 0f;
        hasLastView = false;
        hasRelative = false;
    }

    private static bool TryGetEligibleAircraft(CameraStateManager cam, out Aircraft aircraft)
    {
        aircraft = null;
        if (!(cam.followingUnit is Aircraft candidate)) return false;
        if (candidate.disabled || candidate.HasEjected()) return false;
        if (candidate.Player == null || !candidate.Player.IsLocalPlayer) return false;
        if (candidate.cockpit == null || candidate.cockpit.IsDetached()) return false;
        aircraft = candidate;
        return true;
    }

    private static bool GlobalGateOpen() =>
        !Application.isBatchMode && !DynamicMap.mapMaximized &&
        !GameplayUI.GameIsPaused && !PlayerSettings.cinematicMode &&
        !UnitControlState.ShouldSuppressWingviewAndRadial;

    public void Tick(CameraStateManager cam, ref float panView, ref float tiltView, float viewDistAdjust, float lookAtTargetLerp)
    {
        if (!GlobalGateOpen() || !TryGetEligibleAircraft(cam, out Aircraft aircraft))
        {
            Reset();
            return;
        }

        if (ownship != aircraft || state != cam.currentState)
        {
            Reset();
            ownship = aircraft;
            state = cam.currentState;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (dt <= 0f) return;

        bool freeLooking = hasLastView &&
            (Mathf.Abs(Mathf.DeltaAngle(lastPan, panView)) > 0.05f || Mathf.Abs(tiltView - lastTilt) > 0.05f);
        if (freeLooking) idleTimer = 0f;
        else idleTimer += dt;

        if (idleTimer >= WingviewMath.RecentreIdleSeconds)
        {
            float recentreAlpha = WingviewMath.SmoothingAlpha(1f / WingviewMath.RecentreTau, dt);
            panView = Mathf.LerpAngle(panView, 0f, recentreAlpha);
            tiltView = Mathf.Lerp(tiltView, VanillaRestTilt, recentreAlpha);
        }
        RememberView(panView, tiltView);

        Vector3 vanillaPosition = cam.transform.position;
        Quaternion vanillaRotation = cam.transform.rotation;
        float followDistance = ApplyPose(cam, aircraft, viewDistAdjust, dt,
            Mathf.DeltaAngle(0f, panView), tiltView - VanillaRestTilt);

        if (lookAtTargetLerp > 0f)
        {
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lookAtTargetLerp));
            cam.transform.SetPositionAndRotation(
                Vector3.Lerp(cam.transform.position, vanillaPosition, t),
                Quaternion.Slerp(cam.transform.rotation, vanillaRotation, t));
        }

        WatchForJump(cam, aircraft, followDistance);
    }

    private Vector3 lastRelative;
    private bool hasRelative;
    private float nextJumpLog;

    private void WatchForJump(CameraStateManager cam, Aircraft aircraft, float followDistance)
    {
        Vector3 relative = cam.transform.position - aircraft.transform.position;
        float delta = (relative - lastRelative).magnitude;
        float threshold = WingviewMath.JumpWarningThreshold(followDistance);
        if (hasRelative && delta > threshold && Time.unscaledTime >= nextJumpLog)
        {
            nextJumpLog = Time.unscaledTime + 1f;
            Plugin.Logger?.LogWarning("[Wingview] camera jumped " + delta.ToString("0.0") + " m relative to the aircraft in one frame");
        }
        lastRelative = relative;
        hasRelative = true;
    }

    private float ApplyPose(CameraStateManager cam, Aircraft aircraft, float viewDistAdjust,
        float dt, float panOffsetDeg, float tiltOffsetDeg)
    {
        Transform nose = aircraft.transform;
        Rigidbody rb = cam.followingRB;
        bool hasVelocity = rb != null;
        Vec3 noseDir = FromUnity(nose.forward);
        Vec3 velocity = hasVelocity ? FromUnity(rb.linearVelocity) : Vec3.Zero;
        Vec3 dir = WingviewMath.BlendDirection(noseDir, velocity, hasVelocity);

        float yawDeg = nose.eulerAngles.y;
        float rawRate = hasPrevYaw ? Mathf.DeltaAngle(prevYawDeg, yawDeg) / dt : 0f;
        prevYawDeg = yawDeg;
        hasPrevYaw = true;
        smoothedYawRate = WingviewMath.ExpSmooth(smoothedYawRate, rawRate, WingviewMath.YawRateSmoothingRate, dt);
        float lead = WingviewMath.LookAheadYaw(smoothedYawRate);
        dir = WingviewMath.ApplyYawOffset(dir, lead);

        dir = WingviewMath.ApplyYawOffset(dir, panOffsetDeg);
        dir = WingviewMath.ApplyPitchOffset(dir, -tiltOffsetDeg);

        float distance = WingviewMath.FollowDistance(aircraft.maxRadius, viewDistAdjust) * DistanceScale;
        WingviewMath.Pose pose = WingviewMath.ComputePose(FromUnity(nose.position), dir, Vec3.Up, distance);

        Vec3 target = FromUnity(nose.position);
        Vec3 offset = pose.Eye - target;
        smoothedEye = hasEye
            ? WingviewMath.ExpSmooth(smoothedEye, offset, WingviewMath.PositionSmoothingRate, dt)
            : offset;
        hasEye = true;

        Vector3 eye = ToUnity(target + smoothedEye);
        Vector3 look = ToUnity(pose.LookTarget);

        Vector3 origin = nose.position;
        Vector3 ray = eye - origin;
        float rayLen = ray.magnitude;
        float desiredFraction = 1f;
        if (rayLen > 1e-3f && Physics.Linecast(origin, eye, out RaycastHit hit, PhysicsLayers.StaticsMask))
        {
            float clip = cam.mainCamera != null ? cam.mainCamera.nearClipPlane + 0.1f : 1.1f;
            float clearance = Mathf.Max(1.1f, clip);
            float safeDist = Mathf.Max(0f, hit.distance - clearance);
            desiredFraction = Mathf.Clamp01(safeDist / rayLen);
        }
        smoothedTerrainFraction = hasTerrainFraction
            ? WingviewMath.SmoothTerrainFraction(smoothedTerrainFraction, desiredFraction, dt)
            : desiredFraction;
        hasTerrainFraction = true;
        if (smoothedTerrainFraction < 0.999f)
            eye = origin + ray * smoothedTerrainFraction;

        Vector3 aim = look - eye;
        if (aim.sqrMagnitude < 1e-6f) return distance;
        Quaternion targetRotation = Quaternion.LookRotation(aim, Vector3.up);
        smoothedRotation = hasRotation
            ? Quaternion.Slerp(smoothedRotation, targetRotation, WingviewMath.SmoothingAlpha(WingviewMath.RotationSmoothingRate, dt))
            : targetRotation;
        hasRotation = true;

        cam.transform.SetPositionAndRotation(eye, smoothedRotation);
        return distance;
    }

    private void RememberView(float pan, float tilt) { lastPan = pan; lastTilt = tilt; hasLastView = true; }

    private static Vec3 FromUnity(Vector3 v) => new Vec3(v.x, v.y, v.z);
    private static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
}
