using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

// Optional grip locators for side-by-side seats and articulated yokes.
// All references are local to the aircraft prefab.
internal sealed class CockpitSeatControls : MonoBehaviour
{
    [SerializeField] internal Pilot occupant;
    [SerializeField] internal Transform stick, throttle;
    [SerializeField] internal bool stickOnRight;
    [SerializeField] internal Vector3 stickPalm, throttlePalm;
    [SerializeField] internal Vector3 kneeRest, ankleRest;
    [SerializeField] internal float seatOffset, bodySetback;
    [SerializeField] internal Vector3 stickElbow;
    [SerializeField] internal float stickGripYaw;
    [SerializeField] internal bool shadedSuit;
    [SerializeField] internal bool hasAuthoredBody;
    [SerializeField] internal bool openAir; // no canopy to close, no gear lever and no warning computer
    [SerializeField] internal bool centreStick; // stick between the knees: the body sits as in the game's own seats
    [SerializeField] internal MeshRenderer[] cabinControls;
    private int[] cabinLayers;

    // A cabin drawn by the main camera has no depth in the cockpit pass.
    // Let the moving handles occlude the fingers while the body is visible.
    internal void ShowWithBody(bool visible)
    {
        if (cabinControls == null || visible == (cabinLayers != null)) return;
        if (visible) cabinLayers = new int[cabinControls.Length];
        for (int i = 0; i < cabinControls.Length; i++)
        {
            if (cabinControls[i] == null) continue;
            GameObject part = cabinControls[i].gameObject;
            if (visible) cabinLayers[i] = part.layer;
            part.layer = visible ? PhysicsLayers.Cockpit : cabinLayers[i];
        }
        if (!visible) cabinLayers = null;
    }

    private void OnDisable() => ShowWithBody(false);
}

/// <summary>
/// Shows your own body in the cockpit view: copies the seated pilot, puts the hands on stick and throttle, straps on the
/// kneeboard and runs the canopy reflection.
/// </summary>
internal sealed class CockpitPilot : ILateTickRunner, ISceneService, IClientEffect, System.IDisposable
{
    private ImmersionSettings settings;
    private readonly CockpitPilotRig rig = new CockpitPilotRig();
    private readonly PilotReflection reflection = new PilotReflection();
    private readonly Kneeboard kneeboard = new Kneeboard();
    private Aircraft bound;
    private Transform boundEye;
    private CockpitSeatControls seat;
    private Transform cockpit;
    private ControlInputs inputs;
    private readonly List<SkinnedMeshRenderer> meshes = new List<SkinnedMeshRenderer>(8);
    private readonly List<global::Cockpit> panels = new List<global::Cockpit>(2);
    private readonly List<MeshFilter> handles = new List<MeshFilter>(8);
    private float nextResolveAt, retryAt;
    private bool warned, active, pendingLight;
    private bool enabledCached, pilotControlMotionOnCached, comfortOnCached;
    private float latestAmbient = 1f, latestChestLift = .5f;
    private Vector3 latestForce = Vector3.up;

    internal static CockpitPilot Live { get; private set; }
    private static bool ProfilePilotBodyEnabled => FxBus.LegacyOverrides.PilotBodyEnabled ?? FxBus.Profile.PilotBodyEnabled;
    private static bool ProfilePilotReflectionEnabled => FxBus.LegacyOverrides.PilotReflectionEnabled ?? FxBus.Profile.PilotReflectionEnabled;
    internal bool BodyActive => active && rig.Valid && enabledCached && ProfilePilotBodyEnabled;
    public string EffectId => "cockpit-pilot";

    public CockpitPilot() => Live = this;

    internal void Configure(ImmersionSettings value, KneeboardGallery gallery)
    {
        Live = this;
        BindSettings(settings, subscribe: false);
        settings = value;
        BindSettings(settings, subscribe: true);
        SyncSettingsCache();
        kneeboard.Gallery = gallery;
    }

    private void BindSettings(ImmersionSettings value, bool subscribe)
    {
        if (value == null) return;
        if (subscribe)
        {
            value.Enabled.SettingChanged += OnSettingChanged;
            value.PilotControlMotionEnabled.SettingChanged += OnSettingChanged;
            value.ComfortMotionEnabled.SettingChanged += OnSettingChanged;
        }
        else
        {
            value.Enabled.SettingChanged -= OnSettingChanged;
            value.PilotControlMotionEnabled.SettingChanged -= OnSettingChanged;
            value.ComfortMotionEnabled.SettingChanged -= OnSettingChanged;
        }
    }

    private void OnSettingChanged(object sender, System.EventArgs e) => SyncSettingsCache();

    private void SyncSettingsCache()
    {
        if (settings == null)
        {
            enabledCached = pilotControlMotionOnCached = comfortOnCached = false;
            return;
        }
        enabledCached = settings.Enabled.Value;
        pilotControlMotionOnCached = settings.PilotControlMotionEnabled.Value;
        comfortOnCached = settings.ComfortMotionEnabled.Value;
    }

    internal void MarkKneeboardDirty() => kneeboard.MarkDirty();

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

    public void Dispose()
    {
        BindSettings(settings, subscribe: false);
        settings = null;
        SyncSettingsCache();
        ReleaseFx();
        if (ReferenceEquals(Live, this)) Live = null;
    }

    internal void Tick(Aircraft aircraft, Camera camera, bool cockpitView, Vector3 forceG, float chestLift01, float ambient)
    {
        latestAmbient = ambient; latestForce = forceG; latestChestLift = chestLift01;
        bool wantBody = enabledCached && ProfilePilotBodyEnabled;
        bool wantReflect = enabledCached && ProfilePilotReflectionEnabled;
        active = cockpitView && aircraft != null && !aircraft.disabled && camera != null && (wantBody || wantReflect);
        if (!active)
        {
            reflection.Release();
            kneeboard.SetVisible(false);
            rig.SetBodyVisible(false);
            if (seat != null) seat.ShowWithBody(false);
            if (aircraft != bound || !cockpitView) Release();
            return;
        }
        if (aircraft != bound || aircraft.cockpitViewPoint != boundEye || !rig.Valid)
        {
            // An open seat can already have a rider model. Do not copy the hidden
            // donor crew mesh into the foreground or attach a second kneeboard.
            if (aircraft.cockpitViewPoint != null &&
                aircraft.cockpitViewPoint.TryGetComponent(out CockpitSeatControls controls) && controls.hasAuthoredBody)
            {
                if (bound != null) Release();
                active = false;
                return;
            }
            if (Time.unscaledTime < retryAt) return;
            if (!Bind(aircraft, camera)) { retryAt = Time.unscaledTime + .5f; return; }
            active = true;
        }
        rig.SetBodyVisible(wantBody);
        if (seat != null) seat.ShowWithBody(wantBody);
        kneeboard.SetVisible(wantBody && kneeboard.Bound);
        kneeboard.SetLight(Mathf.Clamp(ambient, .06f, 1f));
        rig.SetLight(ambient);
        pendingLight = true;
    }

    public void LateTick(float dt)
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
        bool motion = pilotControlMotionOnCached;
        bool comfort = comfortOnCached;
        rig.Pose(yaw, latestForce, latestChestLift, look, Time.deltaTime, motion, comfort);
        if (pendingLight) { rig.SetLight(latestAmbient); pendingLight = false; }
        bool reflect = enabledCached && ProfilePilotReflectionEnabled;
        reflection.Tick(rig, cockpit, eye, CockpitCamera(cameras, eye), latestAmbient, reflect);
    }

    // The game draws the cockpit layer, where the body lives, with its own cockpit camera rather than the main one.
    private static Camera CockpitCamera(CameraStateManager cameras, Camera fallback) =>
        cameras != null && cameras.cockpitCamRender != null ? cameras.cockpitCamRender : fallback;

    private bool Bind(Aircraft aircraft, Camera camera)
    {
        Release();
        boundEye = aircraft.cockpitViewPoint;
        seat = boundEye != null ? boundEye.GetComponent<CockpitSeatControls>() : null;
        Pilot candidate = seat != null ? seat.occupant :
            aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
        if (candidate == null) return false;
        if (!Resolve(candidate, out SkinnedMeshRenderer source, out Animator animator)) return false;
        Shader shader = PilotAssets.GetBody();
        if (shader == null || !shader.isSupported)
        {
            if (!warned) { warned = true; Plugin.Logger?.LogWarning("[Immersion] PilotBody shader unavailable; cockpit pilot disabled."); }
            return false;
        }
        if (!rig.Bind(source, animator, shader, CockpitCamera(SceneSingleton<CameraStateManager>.i, camera), PilotOutfit.LookOf(candidate))) return false;
        bound = aircraft;
        inputs = aircraft.GetInputs();
        cockpit = aircraft.cockpit != null ? aircraft.cockpit.transform : aircraft.transform;
        rig.SetFrame(cockpit);
        if (seat != null) rig.FitSeat(boundEye, !seat.centreStick, seat.stickElbow, seat.shadedSuit, seat.bodySetback);
        else rig.FitSeat(boundEye, false);
        if (seat != null && seat.ankleRest != Vector3.zero)
            rig.FitPedals(boundEye, seat.seatOffset, seat.kneeRest, seat.ankleRest);
        nextResolveAt = 0f;
        ResolveGrips();
        AttachKneeboard();
        return true;
    }

    // The cockpit animates these pivots in Update. A throttle's pivot can be metres
    // from its handle, and an aircraft may have a second set at the adjacent seat.
    private struct Control
    {
        internal Transform Pivot;
        internal Vector3 Palm;
        internal float Range;
        internal bool Rotation, Motion, Tube;
        internal readonly bool Level => Rotation && Mathf.Abs(Range) > 30f;

        internal readonly float MaximumReach(Vector3 wrist, Vector3 shoulder, bool stick)
        {
            if (Range == 0f || !float.IsFinite(Range)) return Vector3.Distance(shoulder, Pivot.TransformPoint(wrist));
            float maximum = 0f;
            Vector3 offset = Vector3.Scale(Level ? Palm : wrist, Pivot.localScale);
            Vector3 level = Vector3.Scale(wrist, Pivot.localScale) - offset;
            for (int i = 0; i < (stick ? 9 : 3); i++)
            {
                float travel = Range * i * .5f;
                Quaternion turn = stick ? Quaternion.Euler((i / 3 - 1) * Range, 0, (i % 3 - 1) * Range)
                    : Rotation ? Quaternion.Euler(travel, 0, 0) : Pivot.localRotation;
                Vector3 point = (Motion ? Vector3.forward * travel : Pivot.localPosition) + turn * offset + level;
                Vector3 world = Pivot.parent != null ? Pivot.parent.TransformPoint(point) : point;
                maximum = Mathf.Max(maximum, Vector3.Distance(shoulder, world));
            }
            return maximum;
        }
    }

    private void ResolveGrips()
    {
        if (cockpit == null || (rig.StickBound && rig.ThrottleBound) || Time.unscaledTime < nextResolveAt) return;
        nextResolveAt = Time.unscaledTime + .5f;
        Control stick = default, throttle = default;
        if (seat != null)
        {
            stick.Pivot = seat.stick;
            stick.Palm = seat.stickPalm;
            throttle.Pivot = seat.throttle;
            throttle.Palm = seat.throttlePalm;
        }
        else
        {
            // In flight the physical cockpit can be detached from the aircraft hierarchy.
            cockpit.GetComponentsInChildren(true, panels);
            if (panels.Count == 0) bound.GetComponentsInChildren(true, panels);
            foreach (global::Cockpit panel in panels)
            {
                if (panel == null || panel.aircraft != bound) continue;
                if (panel.joysticks != null)
                    foreach (var lever in panel.joysticks)
                        if (lever != null) Consider(ref stick, lever.transform, lever.range, true, false);
                if (panel.throttles != null)
                    foreach (var lever in panel.throttles)
                        if (lever != null) Consider(ref throttle, lever.transform, lever.range, lever.rotation, lever.motion);
            }
            panels.Clear();
            handles.Clear();
        }

        // Test the actual handle against the seated pilot, never the aircraft centreline.
        bool right = true;
        if (seat != null) right = seat.stickOnRight;
        else if (throttle.Pivot != null) right = LateralOffset(throttle) < .1f;
        else if (stick.Pivot != null) right = LateralOffset(stick) >= -.15f;
        if (rig.StickOnRight != right) kneeboard.Detach();
        rig.SetControlHandedness(right);
        BindGrip(stick, true, right);
        BindGrip(throttle, false, !right);
        rig.PoseFingers();
        rig.CopySeatedPose();

        float LateralOffset(Control control) =>
            Vector3.Dot(control.Pivot.TransformPoint(control.Palm) - rig.Chest.position, cockpit.right);
    }

    private void Consider(ref Control closest, Transform pivot, float range, bool rotation, bool motion)
    {
        if (pivot == null) return;
        // Prefer the handle over small child meshes such as trim wheels.
        pivot.GetComponentsInChildren(true, handles);
        MeshFilter handle = null;
        float largest = 0;
        foreach (MeshFilter filter in handles)
        {
            if (filter == null || filter.sharedMesh == null) continue;
            float size = filter.transform.TransformVector(filter.sharedMesh.bounds.size).sqrMagnitude;
            if (size <= largest) continue;
            largest = size;
            handle = filter;
        }
        if (handle == null) return;
        Vector3 point = handle.transform.TransformPoint(CockpitPilotRig.GripPoint(handle.sharedMesh));
        if (closest.Pivot != null && (point - rig.Chest.position).sqrMagnitude >=
            (closest.Pivot.TransformPoint(closest.Palm) - rig.Chest.position).sqrMagnitude) return;
        closest = new Control
        {
            Pivot = pivot, Palm = pivot.InverseTransformPoint(point), Range = range, Rotation = rotation, Motion = motion,
            Tube = handle.sharedMesh.name == "utilityHelo1_collective"
        };
    }

    private void BindGrip(Control control, bool stick, bool right)
    {
        if (control.Pivot == null || (stick ? rig.StickBound : rig.ThrottleBound)) return;
        Transform shoulder = rig.Bone(right ? "upperarm_R" : "upperarm_L");
        if (shoulder == null) return;
        // Control axes come from the animated pivot. Imported child meshes may be Z-up.
        // A collective's grip runs fore and aft: thumb ahead, fingers round it, the fist leaning towards the forearm.
        Quaternion rotation = control.Tube
            ? Quaternion.LookRotation(new Vector3(0f, .5f, .866f), new Vector3(right ? .12f : -.12f, -.866f, .5f))
            : Quaternion.LookRotation(stick ? Vector3.up : right ? Vector3.left : Vector3.right, Vector3.forward);
        if (stick && seat != null && seat.stickGripYaw != 0f)
            rotation = Quaternion.AngleAxis(seat.stickGripYaw, Vector3.up) * rotation;
        Vector3 offset = rotation * CockpitPilotRig.PalmOffset(stick, right);
        Vector3 wrist = control.Palm - control.Pivot.InverseTransformVector(control.Pivot.rotation * offset);
        float reach = control.MaximumReach(wrist, shoulder.position, stick);
        rig.BindGrip(stick, control.Pivot, control.Palm, wrist, rotation, reach, control.Level);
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
        if (seat != null) seat.ShowWithBody(false);
        reflection.Release();
        kneeboard.Release();
        rig.Release();
        bound = null; boundEye = null; seat = null; cockpit = null; inputs = null;
        active = pendingLight = false;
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
