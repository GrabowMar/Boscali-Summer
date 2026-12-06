using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

internal sealed class CockpitPilot : MonoBehaviour, ISceneService, IClientEffect
{
    private ImmersionSettings settings;
    private readonly CockpitPilotRig rig = new CockpitPilotRig();
    private readonly PilotReflection reflection = new PilotReflection();
    private readonly Kneeboard kneeboard = new Kneeboard();
    private Aircraft bound;
    private Transform cockpit;
    private ControlInputs inputs;
    private readonly List<SkinnedMeshRenderer> meshes = new List<SkinnedMeshRenderer>(8);
    private readonly List<Transform> grips = new List<Transform>(32);
    private Transform stick, throttle;
    private Vector3 stickGrip, throttleGrip;
    private Quaternion stickRotation, throttleRotation;
    private float nextResolveAt, retryAt;
    private bool warned, active, gripResolved, pendingLight;
    private float latestAmbient = 1f, latestChestLift = .5f;
    private Vector3 latestForce = Vector3.up;

    internal static CockpitPilot Live { get; private set; }
    internal bool BodyActive => active && rig.Valid && settings != null && settings.PilotBodyEnabled.Value;
    public string EffectId => "cockpit-pilot";

    internal void Configure(ImmersionSettings value, KneeboardGallery gallery)
    {
        settings = value;
        kneeboard.Gallery = gallery;
    }

    internal void MarkKneeboardDirty() => kneeboard.MarkDirty();

    private void Awake() => Live = this;

    public void ResetForScene()
    {
        Release();
        retryAt = 0f;
    }

    public void ReleaseFx()
    {
        Release();
        PilotAssets.Release();
    }

    private void OnDestroy()
    {
        ReleaseFx();
        if (Live == this) Live = null;
    }

    internal void Tick(Aircraft aircraft, Camera camera, bool cockpitView, Vector3 forceG, float chestLift01, float ambient)
    {
        latestAmbient = ambient; latestForce = forceG; latestChestLift = chestLift01;
        bool wantBody = settings != null && settings.Enabled.Value && settings.PilotBodyEnabled.Value;
        bool wantReflect = settings != null && settings.Enabled.Value && settings.PilotReflectionEnabled.Value &&
            HelmetMath.Sanitize(settings.HelmetReflection.Value, HelmetMath.DefaultReflection) > 0f;
        active = cockpitView && aircraft != null && !aircraft.disabled && camera != null && (wantBody || wantReflect);
        if (!active)
        {
            reflection.Release();
            kneeboard.SetVisible(false);
            rig.SetBodyVisible(false);
            if (aircraft != bound || !cockpitView) Release();
            return;
        }
        if (aircraft != bound || !rig.Valid)
        {
            if (Time.unscaledTime >= retryAt && !Bind(aircraft, camera)) { retryAt = Time.unscaledTime + .5f; return; }
        }
        rig.SetBodyVisible(wantBody);
        kneeboard.SetVisible(wantBody && kneeboard.Bound);
        kneeboard.SetLight(Mathf.Clamp(ambient, .06f, 1f));
        rig.SetLight(ambient);
        pendingLight = true;
    }

    private void LateUpdate()
    {
        if (!active || !rig.Valid || bound == null) return;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera eye = cameras != null ? cameras.mainCamera : null;
        if (eye == null || cockpit == null) { Release(); return; }
        rig.CopySeatedPose();
        ResolveGrips();
        AttachKneeboard();
        kneeboard.Tick();
        float yaw = inputs != null ? inputs.yaw : 0f;
        Quaternion look = Quaternion.Inverse(cockpit.rotation) * eye.transform.rotation;
        bool motion = settings != null && settings.PilotControlMotionEnabled.Value;
        bool comfort = settings != null && settings.ComfortMotionEnabled.Value;
        rig.Pose(yaw, latestForce, latestChestLift, look, Time.deltaTime, motion, comfort);
        if (pendingLight) { rig.SetLight(latestAmbient); pendingLight = false; }
        bool reflect = settings != null && settings.PilotReflectionEnabled.Value &&
            HelmetMath.Sanitize(settings.HelmetReflection.Value, HelmetMath.DefaultReflection) > 0f;
        reflection.Tick(rig, cockpit, eye, CockpitCamera(cameras, eye), latestAmbient, reflect, settings != null ? settings.HelmetReflection.Value : 1f);
    }

    // The game draws the cockpit layer, where the body lives, with its own cockpit camera rather than the main one.
    private static Camera CockpitCamera(CameraStateManager cameras, Camera fallback) =>
        cameras != null && cameras.cockpitCamRender != null ? cameras.cockpitCamRender : fallback;

    private bool Bind(Aircraft aircraft, Camera camera)
    {
        Release();
        Pilot candidate = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
        if (candidate == null) return false;
        if (!Resolve(candidate, out SkinnedMeshRenderer source, out Animator animator)) return false;
        Shader shader = PilotAssets.GetBody();
        if (shader == null || !shader.isSupported)
        {
            if (!warned) { warned = true; Plugin.Logger?.LogWarning("[Immersion] PilotBody shader unavailable; cockpit pilot disabled."); }
            return false;
        }
        if (!rig.Bind(source, animator, shader, CockpitCamera(SceneSingleton<CameraStateManager>.i, camera))) return false;
        bound = aircraft;
        inputs = aircraft.GetInputs();
        cockpit = aircraft.cockpit != null ? aircraft.cockpit.transform : aircraft.transform;
        rig.SetFrame(cockpit);
        gripResolved = false; nextResolveAt = 0f;
        ResolveGrips();
        AttachKneeboard();
        return true;
    }

    private void ResolveGrips()
    {
        if (cockpit == null || gripResolved && (stick == null || stick.gameObject != null) && (throttle == null || throttle.gameObject != null)) return;
        if (Time.unscaledTime < nextResolveAt) return;
        nextResolveAt = Time.unscaledTime + .5f;
        gripResolved = true;
        grips.Clear();
        cockpit.GetComponentsInChildren(true, grips);
        bool rightHandStick = DetectStickOnRight();
        rig.SetControlHandedness(rightHandStick);
        stick = BestGrip(grips, "stick", "cyclic", true, rightHandStick, out stickGrip, out stickRotation, out float stickReach);
        throttle = BestGrip(grips, "throttle", "collective", false, !rightHandStick, out throttleGrip, out throttleRotation, out float throttleReach);
        if (stickReach > 0f) rig.FitControlReach(true, stickReach);
        if (throttleReach > 0f) rig.FitControlReach(false, throttleReach);
        rig.CopySeatedPose();
        rig.AttachControls(stick, stickGrip, stickRotation, throttle, throttleGrip, throttleRotation);
        grips.Clear();
    }

    private void AttachKneeboard()
    {
        if (kneeboard.Bound || !kneeboard.TryBeginBind()) return;
        bool right = !rig.StickOnRight;
        Transform thigh = rig.Bone(right ? "thigh_R" : "thigh_L"), shin = rig.Bone(right ? "shin_R" : "shin_L");
        Shader shader = PilotAssets.GetBody();
        if (thigh == null || shin == null || shader == null || cockpit == null) return;
        kneeboard.Bind(thigh, shin, cockpit.up, right, bound, shader);
        rig.SetCompanion(kneeboard.Renderer);
    }

    private bool DetectStickOnRight()
    {
        float sum = 0f;
        for (int i = 0; i < grips.Count; i++)
        {
            Transform node = grips[i];
            if (node == null || node.GetComponentInChildren<MeshRenderer>(true) == null) continue;
            string name = node.name.ToLowerInvariant();
            if (name.Contains("stick") || name.Contains("cyclic")) sum += cockpit.InverseTransformPoint(node.position).x;
            else if (name.Contains("throttle") || name.Contains("collective")) sum -= cockpit.InverseTransformPoint(node.position).x;
        }
        return sum >= 0f;
    }

    private Transform BestGrip(List<Transform> nodes, string primary, string secondary, bool joystick, bool rightHand,
        out Vector3 gripLocal, out Quaternion gripRotation, out float shoulderDistance)
    {
        gripLocal = Vector3.zero;
        gripRotation = Quaternion.identity;
        shoulderDistance = 0f;
        Transform hand = rig.Bone(rightHand ? "hand_R" : "hand_L"), shoulder = rig.Bone(rightHand ? "upperarm_R" : "upperarm_L");
        if (hand == null || shoulder == null) return null;
        Transform best = null;
        float bestDistance = float.PositiveInfinity;
        for (int i = 0; i < nodes.Count; i++)
        {
            Transform node = nodes[i];
            if (node == null || node.GetComponentInChildren<MeshRenderer>(true) == null) continue;
            string name = node.name.ToLowerInvariant();
            if (!name.Contains(primary) && !name.Contains(secondary)) continue;
            float side = cockpit.InverseTransformPoint(node.position).x;
            if ((rightHand && side < -.15f) || (!rightHand && side > .15f)) continue;
            if (!CockpitPilotRig.TryFindGrip(node, hand, shoulder, rightHand, joystick,
                out Vector3 candidateGrip, out Quaternion candidateRotation, out float candidateDistance)) continue;
            if (candidateDistance < bestDistance)
            {
                bestDistance = candidateDistance;
                best = node;
                gripLocal = candidateGrip;
                gripRotation = candidateRotation;
            }
        }
        if (best == null) shoulderDistance = NearestLeverReach(nodes, primary, secondary, rightHand, shoulder.position);
        return best;
    }

    private float NearestLeverReach(List<Transform> nodes, string primary, string secondary, bool rightHand, Vector3 shoulderPosition)
    {
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < nodes.Count; i++)
        {
            Transform node = nodes[i];
            if (node == null) continue;
            string name = node.name.ToLowerInvariant();
            if (!name.Contains(primary) && !name.Contains(secondary)) continue;
            float side = cockpit.InverseTransformPoint(node.position).x;
            if ((rightHand && side < -.15f) || (!rightHand && side > .15f)) continue;
            foreach (MeshFilter filter in node.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter == null || filter.sharedMesh == null) continue;
                Vector3 palm = filter.transform.TransformPoint(CockpitPilotRig.GripPoint(filter.sharedMesh));
                nearest = Mathf.Min(nearest, Vector3.Distance(shoulderPosition, palm));
            }
        }
        return float.IsFinite(nearest) ? nearest : 0f;
    }

    private bool Resolve(Pilot candidate, out SkinnedMeshRenderer source, out Animator animator)
    {
        source = null; animator = null;
        candidate.GetComponentsInChildren(true, meshes);
        for (int i = 0; i < meshes.Count; i++)
        {
            SkinnedMeshRenderer m = meshes[i];
            if (m != null && m.sharedMesh != null && m.bones != null && m.bones.Length == 16) { source = m; break; }
        }
        meshes.Clear();
        if (source == null) return false;
        animator = source.GetComponentInParent<Animator>();
        return true;
    }

    private void Release()
    {
        reflection.Release();
        kneeboard.Release();
        rig.Release();
        bound = null; cockpit = null; inputs = null; stick = throttle = null;
        active = gripResolved = pendingLight = false;
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["pilotBodyActive"] = active; state["pilotBodyBones"] = rig.TransformCount;
        state["pilotBodyValid"] = rig.Valid;
        state["pilotStickBound"] = rig.StickBound; state["pilotThrottleBound"] = rig.ThrottleBound;
        state["pilotStickError"] = rig.StickGripError; state["pilotThrottleError"] = rig.ThrottleGripError;
        state["pilotKneeboard"] = kneeboard.Bound;
        state["pilotKneeboardMs"] = kneeboard.LastRenderMs;
        state["pilotKneeboardLayoutMs"] = kneeboard.LastLayoutMs;
        state["pilotKneeboardDrawMs"] = kneeboard.LastDrawMs;
        state["pilotKneeboardSide"] = kneeboard.Side;
        reflection.Describe(state);
    }
}
