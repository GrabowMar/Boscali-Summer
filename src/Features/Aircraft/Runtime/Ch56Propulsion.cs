using System;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal struct Ch56RotorMixToken
{
    public bool Active;
    public TandemRotorMixer Mixer;
    public ControlInputs Inputs;
    public float SavedThrottle;
    public bool IsForward;
}

/// <summary>
/// Tandem-rotor flight control mixer, simplePhysics hub lever-arm parity helper,
/// hydraulic kneeling / cruise semi-tuck straddle gear animator, and S-64 aft crane-operator camera toggle.
/// </summary>
[DefaultExecutionOrder(-100)]
internal sealed class TandemRotorMixer : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private RotorShaft forwardShaft;
    [SerializeField] private RotorShaft aftShaft;
    [SerializeField] private Transmission transmission;
    [SerializeField] private TurbineEngine[] engines;
    [SerializeField] private LandingGear[] landingGears;
    [SerializeField] private Transform[] gearLegTransforms;
    [SerializeField] private Transform[] gearCastPoints;
    [SerializeField] private AeroPart[] gearAeroParts;
    [SerializeField] private Transform pilotCamPoint;
    [SerializeField] private Transform craneCamPoint;
    [SerializeField] private Renderer fwdBlurRenderer;
    [SerializeField] private Renderer aftBlurRenderer;

    // Animated cockpit control pivots (gracefully optional if absent on older bundles).
    [SerializeField] private Transform pilotCyclicPivot;
    [SerializeField] private Transform copilotCyclicPivot;
    [SerializeField] private Transform pilotCollectivePivot;
    [SerializeField] private Transform copilotCollectivePivot;
    [SerializeField] private Transform pilotPedalL;
    [SerializeField] private Transform pilotPedalR;
    [SerializeField] private Transform copilotPedalL;
    [SerializeField] private Transform copilotPedalR;
    [SerializeField] private Transform craneStickPivot;
    [SerializeField] private Transform craneHoistLeverPivot;
    [SerializeField] private Transform powerLeverL;
    [SerializeField] private Transform powerLeverR;

    private struct ControlRigCache
    {
        public bool Valid;
        public Quaternion RestRot;
        public Vector3 RestPos;
        public Vector3 PitchAxis;
        public Vector3 RollAxis;
        public Vector3 ForwardAxis;
    }

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    private const float CockpitNearClipM = 0.12f;
    private const float CyclicMaxPitchDeg = 12f;
    private const float CyclicMaxRollDeg = 12f;
    private const float CollectiveMinDeg = 4f;
    private const float CollectiveMaxDeg = -20f;
    private const float PedalMaxShiftM = 0.045f;
    private const float PedalMaxTiltDeg = 6f;
    private const float CraneStickMaxDeg = 10f;
    private const float CraneHoistMinDeg = 8f;
    private const float CraneHoistMaxDeg = -24f;
    // The levers hang from the roof console, so forward (more power) is the negative turn.
    private const float PowerLeverIdleDeg = 18f;
    private const float PowerLeverMaxDeg = -18f;

    private Vector3[] gearRestLocalPos;
    private Transform[] gearVisualTransforms;
    private Vector3[] gearVisualRestLocalPos;
    private Quaternion[] gearVisualRestLocalRot;
    private Vector3[] gearVisualRightAxes;
    private KneelJack[] kneelJacks;
    private float[] gearLegLength;
    private Vector3[] gearCastRestLocalPos;
    private FixedJoint[] gearFixedJoints;
    private Vector3[] gearJointRestConnectedAnchor;
    private bool[] gearJointCaptured;
    private float[] gearBaseDrag;
    private MaterialPropertyBlock blurBlock;
    private int fwdBlurColorPropId;
    private int aftBlurColorPropId;
    private Color fwdBlurBaseColor = Color.white;
    private Color aftBlurBaseColor = Color.white;
    private Quaternion pilotCamRestLocalRot = Quaternion.identity;
    private Quaternion craneCamRestLocalRot = Quaternion.Euler(25f, 180f, 0f);
    private Ch56PodController podController;
    private ControlInputs inputs;
    private float kneelFraction;
    private float tuckFraction;
    private bool kneelRequested;
    private bool craneCameraActive;
    private float lastAppliedTuckDrag = -1f;
    private int lastOperableEngines = -1;
    private float drivetrainIntegrityFactor = 1f;
    private float lastAppliedDrivetrainFactor = 1f;

    private ControlRigCache pilotCyclicCache;
    private ControlRigCache copilotCyclicCache;
    private ControlRigCache pilotCollectiveCache;
    private ControlRigCache copilotCollectiveCache;
    private ControlRigCache pilotPedalLCache;
    private ControlRigCache pilotPedalRCache;
    private ControlRigCache copilotPedalLCache;
    private ControlRigCache copilotPedalRCache;
    private ControlRigCache craneStickCache;
    private ControlRigCache craneHoistCache;
    private ControlRigCache powerLeverLCache;
    private ControlRigCache powerLeverRCache;
    private int boundControlCount;
    private float smoothPitch;
    private float smoothRoll;
    private float smoothCollective;
    private float smoothYaw;
    private float smoothHoist;
    private float smoothPower;
    private bool controlsPrimed;
    private bool nearClipOverridden;
    private float savedNearClip = 0.2f;
    private Renderer[] cachedPilotRenderers;
    private bool pilotRenderersCached;
    private bool pilotHiddenForCockpit;

    internal bool KneelRequested => kneelRequested;
    internal float KneelFraction => kneelFraction;
    internal float TuckFraction => tuckFraction;
    internal bool CraneCameraActive => craneCameraActive;
    internal float SpineClearanceM => Ch56GearMath.SpineNormalM - kneelFraction * Ch56GearMath.KneelStrokeM;
    internal bool IsOeiActive => lastOperableEngines == 1;
    internal float DrivetrainIntegrityFactor => drivetrainIntegrityFactor;
    /// <summary>Front left, front right, rear left, rear right.</summary>
    internal bool HasLeg(int leg) => gearAeroParts == null || leg >= gearAeroParts.Length || gearAeroParts[leg] == null || !gearAeroParts[leg].IsDetached();
    /// <summary>The slower of the two rotors, 1 at full speed.</summary>
    internal float RotorSpeed => forwardShaft != null && aftShaft != null ? Mathf.Min(forwardShaft.GetRPMRatio(), aftShaft.GetRPMRatio()) : 0f;
    internal int OperableEngineCount => CountOperableEngines();
    internal int BoundControlCount => boundControlCount;
    internal float SmoothedCyclicPitchDeg => -smoothPitch * CyclicMaxPitchDeg;
    internal float SmoothedCyclicRollDeg => -smoothRoll * CyclicMaxRollDeg;
    internal float SmoothedCollectiveDeg => Mathf.Lerp(CollectiveMinDeg, CollectiveMaxDeg, smoothCollective);
    internal float SmoothedPedalShiftM => smoothYaw * PedalMaxShiftM;
    internal float SmoothedCraneHoistDeg => Mathf.Lerp(CraneHoistMinDeg, CraneHoistMaxDeg, smoothHoist);
    internal Transform PilotCyclicTransform => pilotCyclicPivot;
    internal Transform PilotCollectiveTransform => pilotCollectivePivot;
    internal Transform PilotPedalLeftTransform => pilotPedalL;
    internal Transform PilotPedalRightTransform => pilotPedalR;
    internal Transform CraneStickTransform => craneStickPivot;
    internal Transform CraneHoistLeverTransform => craneHoistLeverPivot;

    internal void Configure(
        Aircraft owner,
        RotorShaft fwd,
        RotorShaft aft,
        Transmission xmsn,
        TurbineEngine[] turbineEngines,
        LandingGear[] gears,
        Transform[] gearLegs,
        Transform[] castPoints,
        AeroPart[] gearParts,
        Transform pilotView,
        Transform craneView,
        Renderer fwdBlur,
        Renderer aftBlur)
    {
        aircraft = owner;
        forwardShaft = fwd;
        aftShaft = aft;
        transmission = xmsn;
        engines = turbineEngines;
        landingGears = gears;
        gearLegTransforms = gearLegs;
        gearCastPoints = castPoints;
        gearAeroParts = gearParts;
        pilotCamPoint = pilotView;
        craneCamPoint = craneView;
        fwdBlurRenderer = fwdBlur;
        aftBlurRenderer = aftBlur;
    }

    internal void ConfigureCockpitControls(
        Transform pCyclic,
        Transform cpCyclic,
        Transform pCollective,
        Transform cpCollective,
        Transform pPedalL,
        Transform pPedalR,
        Transform cpPedalL,
        Transform cpPedalR,
        Transform craneStick,
        Transform craneHoist,
        Transform pwrL,
        Transform pwrR)
    {
        pilotCyclicPivot = pCyclic;
        copilotCyclicPivot = cpCyclic;
        pilotCollectivePivot = pCollective;
        copilotCollectivePivot = cpCollective;
        pilotPedalL = pPedalL;
        pilotPedalR = pPedalR;
        copilotPedalL = cpPedalL;
        copilotPedalR = cpPedalR;
        craneStickPivot = craneStick;
        craneHoistLeverPivot = craneHoist;
        powerLeverL = pwrL;
        powerLeverR = pwrR;
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        podController = GetComponent<Ch56PodController>();
        if (aircraft != null) inputs = aircraft.GetInputs();

        if (pilotCamPoint != null) pilotCamRestLocalRot = pilotCamPoint.localRotation;
        if (craneCamPoint != null) craneCamRestLocalRot = craneCamPoint.localRotation;

        ResolveMissingCockpitControls();
        CaptureCockpitControlCaches();

        if (gearLegTransforms != null)
        {
            int n = gearLegTransforms.Length;
            gearRestLocalPos = new Vector3[n];
            gearVisualTransforms = new Transform[n];
            gearVisualRestLocalPos = new Vector3[n];
            gearVisualRestLocalRot = new Quaternion[n];
            gearVisualRightAxes = new Vector3[n];
            kneelJacks = new KneelJack[n];
            gearLegLength = new float[n];
            gearFixedJoints = new FixedJoint[n];
            gearJointRestConnectedAnchor = new Vector3[n];
            gearJointCaptured = new bool[n];
            Transform rootTf = aircraft != null ? aircraft.transform : transform;
            for (int i = 0; i < n; i++)
            {
                Transform leg = gearLegTransforms[i];
                if (leg == null) continue;
                gearRestLocalPos[i] = leg.localPosition;
                // Find the authored visual mesh child (Gear_FL/FR/RL/RR) under the AeroPart so kneeling & cruise semi-tuck
                // pivot the trailing-link leg cleanly aft around its sponson trunnion without fighting FixedJoint!
                Transform vis = ResolveGearVisualChild(leg);
                gearVisualTransforms[i] = vis;
                if (vis != null)
                {
                    gearVisualRestLocalPos[i] = vis.localPosition;
                    gearVisualRestLocalRot[i] = vis.localRotation;
                    Vector3 axis = vis.parent != null
                        ? vis.parent.InverseTransformDirection(rootTf.right)
                        : Vector3.right;
                    gearVisualRightAxes[i] = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.right;
                    kneelJacks[i] = KneelJack.Find(rootTf, vis);
                    gearLegLength[i] = vis.name.StartsWith("Gear_F", StringComparison.Ordinal) ? Ch56GearMath.FrontLegM : Ch56GearMath.RearLegM;
                }
            }
        }
        if (gearCastPoints != null)
        {
            gearCastRestLocalPos = new Vector3[gearCastPoints.Length];
            for (int i = 0; i < gearCastPoints.Length; i++)
                if (gearCastPoints[i] != null) gearCastRestLocalPos[i] = gearCastPoints[i].localPosition;
        }
        if (gearAeroParts != null)
        {
            gearBaseDrag = new float[gearAeroParts.Length];
            for (int i = 0; i < gearAeroParts.Length; i++)
                if (gearAeroParts[i] != null) gearBaseDrag[i] = gearAeroParts[i].dragArea;
        }

        blurBlock = new MaterialPropertyBlock();
        CacheBlurMaterialProps(fwdBlurRenderer, out fwdBlurColorPropId, out fwdBlurBaseColor);
        CacheBlurMaterialProps(aftBlurRenderer, out aftBlurColorPropId, out aftBlurBaseColor);
        if (fwdBlurRenderer != null) fwdBlurRenderer.enabled = false;
        if (aftBlurRenderer != null) aftBlurRenderer.enabled = false;
    }

    private void OnDisable()
    {
        RestoreNearClipIfOverridden();
        SetLocalPilotVisibilityForCockpit(false);
    }

    private void CachePilotRenderersIfNeeded()
    {
        if (pilotRenderersCached || aircraft == null || aircraft.pilots == null) return;
        pilotRenderersCached = true;
        var list = new System.Collections.Generic.List<Renderer>(4);
        for (int i = 0; i < aircraft.pilots.Length; i++)
        {
            Pilot p = aircraft.pilots[i];
            if (p == null) continue;
            Renderer[] rens = p.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < rens.Length; r++)
                if (rens[r] != null && !list.Contains(rens[r])) list.Add(rens[r]);
        }
        cachedPilotRenderers = list.ToArray();
    }

    private void SetLocalPilotVisibilityForCockpit(bool hideForCockpit)
    {
        CachePilotRenderersIfNeeded();
        if (hideForCockpit)
        {
            pilotHiddenForCockpit = true;
            if (cachedPilotRenderers == null) return;
            for (int i = 0; i < cachedPilotRenderers.Length; i++)
            {
                Renderer r = cachedPilotRenderers[i];
                if (r == null) continue;
                if (r.enabled) r.enabled = false;
                if (!r.forceRenderingOff) r.forceRenderingOff = true;
            }
            return;
        }

        if (!pilotHiddenForCockpit) return;
        pilotHiddenForCockpit = false;
        if (cachedPilotRenderers != null)
        {
            for (int i = 0; i < cachedPilotRenderers.Length; i++)
            {
                Renderer r = cachedPilotRenderers[i];
                if (r != null && r.forceRenderingOff) r.forceRenderingOff = false;
            }
        }
        if (aircraft != null && aircraft.pilots != null)
        {
            for (int i = 0; i < aircraft.pilots.Length; i++)
                if (aircraft.pilots[i] != null) aircraft.pilots[i].TogglePilotVisibility(true);
        }
    }

    private void ResolveMissingCockpitControls()
    {
        if (pilotCyclicPivot != null && pilotCollectivePivot != null && craneStickPivot != null) return;
        Transform[] children = GetComponentsInChildren<Transform>(true);
        Transform fallbackStick = null;
        Transform fallbackThrottle = null;
        Transform fallbackCraneStick = null;
        for (int i = 0; i < children.Length; i++)
        {
            Transform t = children[i];
            if (t == null) continue;
            string n = t.name;
            if (pilotCyclicPivot == null && n == "PilotCyclic_Pivot") pilotCyclicPivot = t;
            else if (copilotCyclicPivot == null && n == "CopilotCyclic_Pivot") copilotCyclicPivot = t;
            else if (pilotCollectivePivot == null && n == "PilotCollective_Pivot") pilotCollectivePivot = t;
            else if (copilotCollectivePivot == null && n == "CopilotCollective_Pivot") copilotCollectivePivot = t;
            else if (pilotPedalL == null && n == "PilotPedal_L") pilotPedalL = t;
            else if (pilotPedalR == null && n == "PilotPedal_R") pilotPedalR = t;
            else if (copilotPedalL == null && n == "CopilotPedal_L") copilotPedalL = t;
            else if (copilotPedalR == null && n == "CopilotPedal_R") copilotPedalR = t;
            else if (craneStickPivot == null && n == "CraneStick_Pivot") craneStickPivot = t;
            else if (craneHoistLeverPivot == null && n == "CraneHoistLever_Pivot") craneHoistLeverPivot = t;
            else if (powerLeverL == null && (n == "PowerLever_Pivot" || n == "PowerLever_L" || n == "FADEC_Lever_L" || n == "PowerLeverL_Pivot")) powerLeverL = t;
            else if (powerLeverR == null && (n == "PowerLever_R" || n == "FADEC_Lever_R" || n == "PowerLeverR_Pivot")) powerLeverR = t;
            else if (fallbackStick == null && n == "Stick") fallbackStick = t;
            else if (fallbackThrottle == null && n == "Throttle") fallbackThrottle = t;
            else if (fallbackCraneStick == null && n == "CraneHoverStick") fallbackCraneStick = t;
        }
        if (pilotCyclicPivot == null) pilotCyclicPivot = fallbackStick;
        if (pilotCollectivePivot == null) pilotCollectivePivot = fallbackThrottle;
        if (craneStickPivot == null) craneStickPivot = fallbackCraneStick;
    }

    private void CaptureCockpitControlCaches()
    {
        boundControlCount = 0;
        Transform root = aircraft != null ? aircraft.transform : transform;
        pilotCyclicCache = CaptureControlRig(pilotCyclicPivot, root, ref boundControlCount);
        copilotCyclicCache = CaptureControlRig(copilotCyclicPivot, root, ref boundControlCount);
        pilotCollectiveCache = CaptureControlRig(pilotCollectivePivot, root, ref boundControlCount);
        copilotCollectiveCache = CaptureControlRig(copilotCollectivePivot, root, ref boundControlCount);
        pilotPedalLCache = CaptureControlRig(pilotPedalL, root, ref boundControlCount);
        pilotPedalRCache = CaptureControlRig(pilotPedalR, root, ref boundControlCount);
        copilotPedalLCache = CaptureControlRig(copilotPedalL, root, ref boundControlCount);
        copilotPedalRCache = CaptureControlRig(copilotPedalR, root, ref boundControlCount);
        craneStickCache = CaptureControlRig(craneStickPivot, root, ref boundControlCount);
        craneHoistCache = CaptureControlRig(craneHoistLeverPivot, root, ref boundControlCount);
        powerLeverLCache = CaptureControlRig(powerLeverL, root, ref boundControlCount);
        powerLeverRCache = CaptureControlRig(powerLeverR, root, ref boundControlCount);
    }

    private static ControlRigCache CaptureControlRig(Transform pivot, Transform aircraftRoot, ref int count)
    {
        if (pivot == null) return default;
        count++;
        Transform parent = pivot.parent;
        Vector3 pitchAxis = parent != null ? parent.InverseTransformDirection(aircraftRoot.right) : Vector3.right;
        Vector3 rollAxis = parent != null ? parent.InverseTransformDirection(aircraftRoot.forward) : Vector3.forward;
        if (pitchAxis.sqrMagnitude < 1e-6f) pitchAxis = Vector3.right;
        else pitchAxis.Normalize();
        if (rollAxis.sqrMagnitude < 1e-6f) rollAxis = Vector3.forward;
        else rollAxis.Normalize();
        return new ControlRigCache
        {
            Valid = true,
            RestRot = pivot.localRotation,
            RestPos = pivot.localPosition,
            PitchAxis = pitchAxis,
            RollAxis = rollAxis,
            ForwardAxis = rollAxis,
        };
    }

    private void RestoreNearClipIfOverridden()
    {
        if (!nearClipOverridden) return;
        nearClipOverridden = false;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.mainCamera != null)
            cam.mainCamera.nearClipPlane = savedNearClip;
    }

    private void UpdateCockpitControls(float dt)
    {
        if (boundControlCount <= 0 || aircraft == null) return;
        if (inputs == null) inputs = aircraft.GetInputs();
        if (inputs == null) return;
        if (podController == null) podController = GetComponent<Ch56PodController>();

        float targetPitch = Mathf.Clamp(inputs.pitch, -1f, 1f);
        float targetRoll = Mathf.Clamp(inputs.roll, -1f, 1f);
        float targetColl = Mathf.Clamp01(inputs.throttle);
        float targetYaw = Mathf.Clamp(inputs.yaw, -1f, 1f);

        float hoistTarget = Mathf.Clamp01(
            kneelFraction * 0.55f +
            (podController != null && podController.RampOrDoorsOpen ? 0.35f : 0f) +
            (podController != null && podController.PodSystemDeployed ? 0.35f : 0f) +
            targetColl * 0.25f);
        float powerTarget = aircraft.Ignition ? (0.35f + 0.65f * targetColl) : 0f;

        if (!controlsPrimed || dt <= 0f)
        {
            smoothPitch = targetPitch;
            smoothRoll = targetRoll;
            smoothCollective = targetColl;
            smoothYaw = targetYaw;
            smoothHoist = hoistTarget;
            smoothPower = powerTarget;
            controlsPrimed = true;
        }
        else
        {
            float alpha = 1f - Mathf.Exp(-14f * Mathf.Min(dt, 0.1f));
            smoothPitch = Mathf.Lerp(smoothPitch, targetPitch, alpha);
            smoothRoll = Mathf.Lerp(smoothRoll, targetRoll, alpha);
            smoothCollective = Mathf.Lerp(smoothCollective, targetColl, alpha);
            smoothYaw = Mathf.Lerp(smoothYaw, targetYaw, alpha);
            smoothHoist = Mathf.Lerp(smoothHoist, hoistTarget, alpha);
            smoothPower = Mathf.Lerp(smoothPower, powerTarget, alpha);
        }

        float cyclicPitchDeg = -smoothPitch * CyclicMaxPitchDeg;
        float cyclicRollDeg = -smoothRoll * CyclicMaxRollDeg;
        ApplyDualAxis(pilotCyclicPivot, in pilotCyclicCache, cyclicPitchDeg, cyclicRollDeg);
        ApplyDualAxis(copilotCyclicPivot, in copilotCyclicCache, cyclicPitchDeg, cyclicRollDeg);

        float collDeg = Mathf.Lerp(CollectiveMinDeg, CollectiveMaxDeg, smoothCollective);
        ApplySingleAxis(pilotCollectivePivot, in pilotCollectiveCache, collDeg);
        ApplySingleAxis(copilotCollectivePivot, in copilotCollectiveCache, collDeg);

        ApplyPedal(pilotPedalL, in pilotPedalLCache, -smoothYaw);
        ApplyPedal(pilotPedalR, in pilotPedalRCache, +smoothYaw);
        ApplyPedal(copilotPedalL, in copilotPedalLCache, -smoothYaw);
        ApplyPedal(copilotPedalR, in copilotPedalRCache, +smoothYaw);

        // Aft crane operator faces 180 deg opposite to forward flight deck.
        ApplyDualAxis(craneStickPivot, in craneStickCache, smoothPitch * CraneStickMaxDeg, smoothRoll * CraneStickMaxDeg);
        float hoistDeg = Mathf.Lerp(CraneHoistMinDeg, CraneHoistMaxDeg, smoothHoist);
        ApplySingleAxis(craneHoistLeverPivot, in craneHoistCache, hoistDeg);

        float powerDeg = Mathf.Lerp(PowerLeverIdleDeg, PowerLeverMaxDeg, smoothPower);
        ApplySingleAxis(powerLeverL, in powerLeverLCache, powerDeg);
        ApplySingleAxis(powerLeverR, in powerLeverRCache, powerDeg);
    }

    private static void ApplyDualAxis(Transform pivot, in ControlRigCache rig, float pitchDeg, float rollDeg)
    {
        if (!rig.Valid || pivot == null) return;
        pivot.localRotation =
            Quaternion.AngleAxis(pitchDeg, rig.PitchAxis) *
            Quaternion.AngleAxis(rollDeg, rig.RollAxis) *
            rig.RestRot;
    }

    private static void ApplySingleAxis(Transform pivot, in ControlRigCache rig, float deg)
    {
        if (!rig.Valid || pivot == null) return;
        pivot.localRotation = Quaternion.AngleAxis(deg, rig.PitchAxis) * rig.RestRot;
    }

    private static void ApplyPedal(Transform pivot, in ControlRigCache rig, float pushSigned)
    {
        if (!rig.Valid || pivot == null) return;
        pivot.localPosition = rig.RestPos + rig.ForwardAxis * (pushSigned * PedalMaxShiftM);
        pivot.localRotation = Quaternion.AngleAxis(pushSigned * PedalMaxTiltDeg, rig.PitchAxis) * rig.RestRot;
    }

    private static void CacheBlurMaterialProps(Renderer blurRen, out int colorPropId, out Color baseColor)
    {
        colorPropId = 0;
        baseColor = Color.white;
        if (blurRen == null) return;
        Material mat = blurRen.sharedMaterial;
        if (mat == null) return;
        if (mat.HasProperty(BaseColorId))
        {
            colorPropId = BaseColorId;
            baseColor = mat.GetColor(BaseColorId);
        }
        else if (mat.HasProperty(ColorId))
        {
            colorPropId = ColorId;
            baseColor = mat.GetColor(ColorId);
        }
    }

    private void Update()
    {
        if (aircraft == null || aircraft.disabled) return;
        UpdateRotorBlur(forwardShaft, fwdBlurRenderer, fwdBlurColorPropId, fwdBlurBaseColor);
        UpdateRotorBlur(aftShaft, aftBlurRenderer, aftBlurColorPropId, aftBlurBaseColor);
    }

    private void LateUpdate()
    {
        if (aircraft == null || aircraft.disabled || !GameManager.IsLocalAircraft(aircraft))
        {
            RestoreNearClipIfOverridden();
            SetLocalPilotVisibilityForCockpit(false);
            return;
        }

        // Animate cyclic, collective, rudder pedals, FADEC levers, and aft crane hover/hoist controls smoothly
        // in both 1st-person cockpit view and interior cabin camera angles (zero GC allocations).
        UpdateCockpitControls(Time.deltaTime);

        if (CameraStateManager.cameraMode != CameraMode.cockpit)
        {
            RestoreNearClipIfOverridden();
            SetLocalPilotVisibilityForCockpit(false);
            return;
        }
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam == null || cam.followingUnit != aircraft)
        {
            RestoreNearClipIfOverridden();
            SetLocalPilotVisibilityForCockpit(false);
            return;
        }

        // Guarantee zero local pilot arm/glove/helmet intrusion over TacScreen or CraneDisplay in 1st-person cockpit mode
        // while restoring the seated pilot cleanly in 3rd-person orbit & wide interior views.
        SetLocalPilotVisibilityForCockpit(true);

        // Prevent close instrument bezel / cyclic grip / crane console clipping while seated inside CH-56.
        if (cam.mainCamera != null)
        {
            if (!nearClipOverridden)
            {
                savedNearClip = cam.mainCamera.nearClipPlane;
                nearClipOverridden = true;
            }
            if (cam.mainCamera.nearClipPlane > CockpitNearClipM + 0.001f)
                cam.mainCamera.nearClipPlane = CockpitNearClipM;
        }

        // Defeat vanilla CameraCockpitState.EnterState overwriting cockpitViewPoint.rotation with cockpit.rotation,
        // preserving exact authored pilot & 180-deg aft crane sightlines from BS_CH56Condor.
        Transform activeView = craneCameraActive ? craneCamPoint : pilotCamPoint;
        if (activeView != null)
        {
            Quaternion targetRot = craneCameraActive ? craneCamRestLocalRot : pilotCamRestLocalRot;
            activeView.localRotation = targetRot;
            if (aircraft.cockpitViewPoint != activeView)
                aircraft.cockpitViewPoint = activeView;
            if (cam.cameraPivot != null && cam.cameraPivot.transform.parent != activeView)
                cam.cameraPivot.transform.SetParent(activeView, false);
        }

        // Smoothly clamp cockpit inertia/shake and head-pan lean inside the canopy frame to prevent glass/mullion clipping.
        if (cam.cameraPivot != null)
        {
            Vector3 lp = cam.cameraPivot.transform.localPosition;
            Vector3 clampedPivot = new Vector3(
                Mathf.Clamp(lp.x, -0.11f, 0.11f),
                Mathf.Clamp(lp.y, -0.09f, 0.11f),
                Mathf.Clamp(lp.z, -0.10f, 0.11f));
            if ((lp - clampedPivot).sqrMagnitude > 1e-6f)
                cam.cameraPivot.transform.localPosition = clampedPivot;
        }
        Vector3 camLp = cam.transform.localPosition;
        Vector3 clampedCam = new Vector3(
            Mathf.Clamp(camLp.x, -0.16f, 0.16f),
            Mathf.Clamp(camLp.y, -0.09f, 0.13f),
            Mathf.Clamp(camLp.z, -0.08f, 0.20f));
        if ((camLp - clampedCam).sqrMagnitude > 1e-6f)
            cam.transform.localPosition = clampedCam;
    }

    private void UpdateRotorBlur(
        RotorShaft shaft,
        Renderer blurRen,
        int colorPropId,
        Color baseColor)
    {
        if (blurRen == null) return;
        float rawRpm = shaft != null && !shaft.detached ? shaft.GetRPMRatio() : 0f;
        // Scale blur smoothly with slow-motion while preserving cruise blur when paused (Time.timeScale == 0).
        // Keep solid BERP blades visible alongside the feathered <=0.38-alpha blur disc so low tarmac angles never look bald.
        float effectiveRpm = Time.timeScale > 0.01f ? rawRpm * Mathf.Clamp01(Time.timeScale) : rawRpm;

        float blurAlpha = Ch56TandemMixerMath.ComputeRotorBlurAlpha(effectiveRpm);
        bool blurVisible = blurAlpha > 0.004f;
        if (blurRen.enabled != blurVisible) blurRen.enabled = blurVisible;

        if (blurVisible && colorPropId != 0)
        {
            if (blurBlock == null) blurBlock = new MaterialPropertyBlock();
            blurRen.GetPropertyBlock(blurBlock);
            Color c = baseColor;
            c.a = Mathf.Clamp01(baseColor.a * blurAlpha);
            blurBlock.SetColor(colorPropId, c);
            blurRen.SetPropertyBlock(blurBlock);
        }
    }

    internal void SetAuthoritativeKneel(bool requested)
    {
        if (aircraft == null || aircraft.disabled) return;
        if (requested)
        {
            bool wow = IsWeightOnWheels();
            float gndSpeed = GetHorizontalSpeedMs();
            float vertSpeed = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
            float coll = inputs != null ? inputs.throttle : 0f;
            if (!Ch56GearMath.CanKneelWithMotion(wow, gndSpeed, aircraft.radarAlt, vertSpeed, coll))
            {
                if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
                    SceneSingleton<AircraftActionsReport>.i.ReportText("KNEEL BLOCKED: WEIGHT-ON-WHEELS < 5 KT REQUIRED", 3.5f);
                return;
            }
        }
        kneelRequested = requested;
        if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText(kneelRequested ? "STRADDLE GEAR: KNEELING (-0.85 m)" : "STRADDLE GEAR: NORMAL STANCE", 3f);
    }

    internal void ApplyRemoteKneel(bool requested) => kneelRequested = requested;

    internal void ToggleKneel()
    {
        if (aircraft == null) return;
        Ch56Net.SendIntent(aircraft, Ch56Net.KneelAction, (byte)(kneelRequested ? 0 : 1));
    }

    internal void ToggleCraneCameraView()
    {
        if (aircraft == null || aircraft.disabled || !GameManager.IsLocalAircraft(aircraft)) return;
        if (pilotCamPoint == null || craneCamPoint == null) return;

        craneCameraActive = !craneCameraActive;
        Transform targetView = craneCameraActive ? craneCamPoint : pilotCamPoint;
        targetView.localRotation = craneCameraActive ? craneCamRestLocalRot : pilotCamRestLocalRot;
        aircraft.cockpitViewPoint = targetView;

        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (cam != null && cam.followingUnit == aircraft && CameraStateManager.cameraMode == CameraMode.cockpit && cam.cameraPivot != null)
        {
            cam.cameraPivot.transform.SetParent(targetView, false);
            cam.cameraPivot.transform.localPosition = Vector3.zero;
            cam.cameraPivot.transform.localRotation = Quaternion.identity;
        }
        if (SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText(craneCameraActive ? "VIEW: AFT CRANE OPERATOR STATION (180°)" : "VIEW: FORWARD FLIGHT DECK", 2.5f);
    }

    private float GetHorizontalSpeedMs()
    {
        if (aircraft == null) return 0f;
        if (aircraft.rb == null) return aircraft.speed;
        Vector3 v = aircraft.rb.linearVelocity;
        return Mathf.Sqrt(v.x * v.x + v.z * v.z);
    }

    private bool IsWeightOnWheels()
    {
        if (aircraft == null) return false;
        float vy = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
        if (Mathf.Abs(vy) > Ch56GearMath.KneelMaxVerticalSpeedMs) return false;

        if (landingGears != null && landingGears.Length > 0)
        {
            bool hasEnabledGear = false;
            for (int i = 0; i < landingGears.Length; i++)
            {
                LandingGear lg = landingGears[i];
                if (lg == null || !lg.enabled) continue;
                hasEnabledGear = true;
                if (lg.WeightOnWheel(0.02f)) return true;
            }
            if (hasEnabledGear) return false;
        }

        // Fallback when gear suspension components are unavailable: strictly require deck height & near-zero climb.
        return aircraft.IsLanded() && aircraft.radarAlt <= 3.75f && GetHorizontalSpeedMs() <= Ch56GearMath.KneelMaxGroundSpeedMs;
    }

    internal void SetDrivetrainIntegrityFactor(float factor)
    {
        float clamped = Mathf.Clamp01(factor);
        if (Mathf.Abs(clamped - drivetrainIntegrityFactor) <= 0.001f) return;
        drivetrainIntegrityFactor = clamped;
        SyncEngineAndTransmissionRatings(CountOperableEngines());
    }

    internal void RefreshPowerRatingsNow()
    {
        SyncEngineAndTransmissionRatings(CountOperableEngines());
    }

    private void SyncEngineAndTransmissionRatings(int operable)
    {
        float capWatts = Ch56TandemMixerMath.ComputeEffectivePowerCapKw(operable) * drivetrainIntegrityFactor * 1000f;
        float perShaftWatts = capWatts * 0.5f;
        if (forwardShaft != null) forwardShaft.nominalPower = perShaftWatts;
        if (aftShaft != null) aftShaft.nominalPower = perShaftWatts;

        if (operable == lastOperableEngines && Mathf.Abs(drivetrainIntegrityFactor - lastAppliedDrivetrainFactor) <= 0.005f)
            return;
        int prevOperable = lastOperableEngines;
        lastOperableEngines = operable;
        lastAppliedDrivetrainFactor = drivetrainIntegrityFactor;

        float engineRatingWatts = Ch56TandemMixerMath.ComputePerEngineRatingKw(operable) * 1000f;
        if (engines != null)
        {
            float altKm = aircraft != null ? aircraft.GlobalPosition().y * 0.001f : 0f;
            for (int i = 0; i < engines.Length; i++)
            {
                TurbineEngine eng = engines[i];
                if (eng == null) continue;
                eng.maxPower = engineRatingWatts;
                float altFactor = eng.powerAltitudeCurve != null ? eng.powerAltitudeCurve.Evaluate(altKm) : 1f;
                eng.altAdjustedMaxPower = engineRatingWatts * altFactor;
            }
        }

        // Update Transmission.maxPowerOutput so a single surviving engine reaches full 1.0 throttle (5,100 kW OEI)
        // instead of stalling at ~0.55 throttle against the dead twin's 9,300 kW denominator,
        // and reflects any SyncShaft_Dorsal / Pylon transmission degradation cleanly without dividing by zero.
        if (transmission != null)
            transmission.maxPowerOutput = Mathf.Max(1000f, operable * engineRatingWatts * Mathf.Max(0.05f, drivetrainIntegrityFactor));

        if (prevOperable >= 2 && operable == 1 && aircraft != null &&
            GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
        {
            SceneSingleton<AircraftActionsReport>.i.ReportText("ENGINE FAILURE: OEI CONTINGENCY 5,100 kW ACTIVE", 4f);
        }
    }

    private int CountOperableEngines()
    {
        if (engines == null || engines.Length == 0) return 2;
        int count = 0;
        for (int i = 0; i < engines.Length; i++)
            if (engines[i] != null && engines[i].operable) count++;
        return count;
    }

    private void FixedUpdate()
    {
        if (aircraft == null || aircraft.disabled) return;
        if (inputs == null) inputs = aircraft.GetInputs();
        if (podController == null) podController = GetComponent<Ch56PodController>();

        float dt = Time.fixedDeltaTime;
        bool wow = IsWeightOnWheels();
        float coll = inputs != null ? inputs.throttle : 0f;
        float horizSpeed = GetHorizontalSpeedMs();
        float vertSpeed = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;

        // Enforce OEI 5,100 kW contingency authority & 8,600 kW combining gearbox limit across engines, xmsn & shafts.
        int operable = CountOperableEngines();
        SyncEngineAndTransmissionRatings(operable);

        // Pedal torque while both counter-rotating rotors are intact.
        if (!aircraft.remoteSim && aircraft.rb != null && inputs != null &&
            forwardShaft != null && aftShaft != null &&
            !forwardShaft.detached && !aftShaft.detached)
        {
            float avgRpm = 0.5f * (forwardShaft.GetRPMRatio() + aftShaft.GetRPMRatio());
            float yawTorqueNm = Ch56TandemMixerMath.ComputeTandemYawControlNm(inputs.yaw, avgRpm);
            if (Mathf.Abs(yawTorqueNm) > 1f)
                aircraft.rb.AddTorque(aircraft.transform.up * yawTorqueNm, ForceMode.Force);
        }

        // Step hydraulic kneeling & cruise semi-tuck gear controller with real WoW, groundspeed, and liftoff abort.
        Ch56GearStepResult gearStep = Ch56GearMath.StepWithMotion(
            kneelFraction, tuckFraction, kneelRequested, wow,
            horizSpeed, aircraft.speed, aircraft.radarAlt, vertSpeed, coll, dt);
        kneelFraction = gearStep.KneelFraction;
        tuckFraction = gearStep.TuckFraction;
        if (gearStep.KneelClearedBySafety && kneelRequested)
        {
            kneelRequested = false;
            if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText("STRADDLE GEAR: KNEEL AUTO-ABORTED (SAFETY INTERLOCK)", 3f);
            if (GameAccess.IsServer()) Ch56Net.Broadcast(aircraft);
        }

        ApplyGearArticulationAndDrag();
    }

    /// <summary>
    /// The jack that lets one leg down: its cylinder hangs in the arm, its rod on the leg. Whatever the leg does, the two keep looking at
    /// each other, so the rod slides in the cylinder.
    /// </summary>
    private readonly struct KneelJack
    {
        private readonly Transform craft;
        private readonly Transform cylinder;
        private readonly Transform rod;
        private readonly Vector3 restAxis;
        private readonly Quaternion cylinderRest;
        private readonly Quaternion rodRest;

        private KneelJack(Transform craft, Transform cylinder, Transform rod)
        {
            this.craft = craft;
            this.cylinder = cylinder;
            this.rod = rod;
            restAxis = craft.InverseTransformDirection(rod.position - cylinder.position);
            Quaternion level = Quaternion.Inverse(craft.rotation);
            cylinderRest = level * cylinder.rotation;
            rodRest = level * rod.rotation;
        }

        /// <summary>The pair that belongs to the leg Gear_xx; an empty one for a model without jacks.</summary>
        internal static KneelJack Find(Transform craft, Transform leg)
        {
            string tag = leg.name.StartsWith("Gear_", StringComparison.Ordinal) ? leg.name.Substring(5) : null;
            Transform rod = tag != null ? leg.Find("GearRod_" + tag) : null;
            if (rod == null) return default;
            foreach (Transform t in craft.GetComponentsInChildren<Transform>(true))
                if (string.Equals(t.name, "GearJack_" + tag, StringComparison.Ordinal))
                    return new KneelJack(craft, t, rod);
            return default;
        }

        internal void Aim()
        {
            if (craft == null || cylinder == null || rod == null) return;
            Vector3 axis = craft.InverseTransformDirection(rod.position - cylinder.position);
            if (axis.sqrMagnitude < 1e-4f) return;
            Quaternion turn = craft.rotation * Quaternion.FromToRotation(restAxis, axis);
            cylinder.rotation = turn * cylinderRest;
            rod.rotation = turn * rodRest;
        }
    }

    private static Transform ResolveGearVisualChild(Transform leg)
    {
        if (leg == null) return null;
        for (int c = 0; c < leg.childCount; c++)
        {
            Transform child = leg.GetChild(c);
            if (child == null) continue;
            if (child.name == leg.name && child.GetComponent<Renderer>() != null)
                return child;
        }
        for (int c = 0; c < leg.childCount; c++)
        {
            Transform child = leg.GetChild(c);
            if (child != null && child.GetComponent<Renderer>() != null &&
                !child.name.EndsWith("_Stump", StringComparison.Ordinal) &&
                !child.name.EndsWith("_Piece", StringComparison.Ordinal))
                return child;
        }
        return null;
    }

    private void ApplyGearArticulationAndDrag()
    {
        // Ground kneeling retracts gear legs straight upward (+0.85 m inside sponson cavity) so spine settles to 2.40 m;
        // airborne cruise semi-tuck pivots the trailing-link visual leg +58 deg aft around its sponson trunnion
        // so tires lift ~1.35 m cleanly behind the sponsons with ZERO upper-oleo roof protrusion or pod clipping!
        float kneelUp = kneelFraction * Ch56GearMath.KneelStrokeM;
        float castUp = kneelUp + tuckFraction * Ch56GearMath.TuckUpM;
        float castAft = -tuckFraction * Ch56GearMath.TuckAftM;

        if (gearCastPoints != null && gearCastRestLocalPos != null)
        {
            for (int i = 0; i < gearCastPoints.Length && i < gearCastRestLocalPos.Length; i++)
            {
                Transform cast = gearCastPoints[i];
                if (cast == null) continue;
                Vector3 rest = gearCastRestLocalPos[i];
                cast.localPosition = new Vector3(rest.x, rest.y + castUp, rest.z + castAft);
            }
        }

        if (gearLegTransforms != null && gearRestLocalPos != null)
        {
            for (int i = 0; i < gearLegTransforms.Length && i < gearRestLocalPos.Length; i++)
            {
                Transform leg = gearLegTransforms[i];
                if (leg == null) continue;
                AeroPart gp = gearAeroParts != null && i < gearAeroParts.Length ? gearAeroParts[i] : null;
                if (gp != null && gp.IsDetached()) continue;

                if (gearVisualTransforms != null && i < gearVisualTransforms.Length && gearVisualTransforms[i] != null)
                {
                    // Keep the visual trunnion pinned inside the sponson tip socket while kneeling moves the AeroPart +kneelUp,
                    // and pivot the trailing-link leg cleanly aft (+X pitch in Unity LH): kneeling just as far as keeps its wheels on
                    // the ground (the front legs are shorter and swing further), in the cruise tuck by 52 deg.
                    float swingDeg = Mathf.Clamp(
                        Ch56GearMath.KneelSwingDeg(kneelFraction, gearLegLength[i]) + tuckFraction * Ch56GearMath.TuckSwingAftDeg,
                        0f,
                        Ch56GearMath.TuckSwingAftDeg);
                    Vector3 visRest = gearVisualRestLocalPos != null && i < gearVisualRestLocalPos.Length
                        ? gearVisualRestLocalPos[i]
                        : Vector3.zero;
                    gearVisualTransforms[i].localPosition = new Vector3(visRest.x, visRest.y - kneelUp, visRest.z);
                    gearVisualTransforms[i].localRotation =
                        Quaternion.AngleAxis(swingDeg, gearVisualRightAxes[i]) *
                        gearVisualRestLocalRot[i];
                    if (kneelJacks != null && i < kneelJacks.Length) kneelJacks[i].Aim();
                }

                Vector3 rest = gearRestLocalPos[i];
                bool complexRb = gp != null && gp.rb != null && aircraft != null && aircraft.rb != null && gp.rb != aircraft.rb;
                if (complexRb && gearFixedJoints != null && i < gearFixedJoints.Length)
                {
                    FixedJoint fj = gearFixedJoints[i];
                    if (fj == null)
                    {
                        fj = gp.GetComponent<FixedJoint>();
                        gearFixedJoints[i] = fj;
                    }
                    if (fj != null)
                    {
                        if (!gearJointCaptured[i])
                        {
                            // Unity leaves fj.connectedAnchor at Vector3.zero while autoConfigureConnectedAnchor is true!
                            // Compute the true sponson-tip connectedAnchor from rest local position so PhysX never snaps
                            // Gear_FL/FR/RL/RR inboard to Sponson_* origin (preserves full 5.20 m straddle track!).
                            Vector3 restWorld = leg.parent != null ? leg.parent.TransformPoint(rest) : leg.position;
                            Vector3 anchorWorld = restWorld + leg.TransformVector(fj.anchor);
                            Vector3 computedAnchor = fj.connectedBody != null
                                ? fj.connectedBody.transform.InverseTransformPoint(anchorWorld)
                                : rest;
                            fj.autoConfigureConnectedAnchor = false;
                            gearJointRestConnectedAnchor[i] = computedAnchor;
                            gearJointCaptured[i] = true;
                        }
                        Vector3 anchorRest = gearJointRestConnectedAnchor[i];
                        fj.connectedAnchor = new Vector3(anchorRest.x, anchorRest.y + kneelUp, anchorRest.z);
                        continue;
                    }
                }
                leg.localPosition = new Vector3(rest.x, rest.y + kneelUp, rest.z);
            }
        }

        if (gearAeroParts != null && gearBaseDrag != null && Mathf.Abs(tuckFraction - lastAppliedTuckDrag) > 0.02f)
        {
            lastAppliedTuckDrag = tuckFraction;
            float scale = Mathf.Lerp(1f, 0.25f, tuckFraction);
            for (int i = 0; i < gearAeroParts.Length && i < gearBaseDrag.Length; i++)
            {
                AeroPart gp = gearAeroParts[i];
                if (gp != null) gp.dragArea = gearBaseDrag[i] * scale;
            }
        }
    }

    internal Ch56RotorMixToken BeginRotorPhysicsStep(RotorShaft shaft)
    {
        var token = default(Ch56RotorMixToken);
        if (shaft == null || aircraft == null || aircraft.disabled) return token;
        if (shaft != forwardShaft && shaft != aftShaft) return token;
        ControlInputs shaftInputs = shaft.inputs != null ? shaft.inputs : aircraft.GetInputs();
        if (shaftInputs == null) return token;

        bool isFwd = shaft == forwardShaft;
        Ch56PodKind pod = podController != null ? podController.ActivePod : Ch56PodKind.Bare;
        float fuelFrac = aircraft.GetFuelLevel();
        float cgBias = Ch56TandemMixerMath.ComputePodCgTrimBias(pod, fuelFrac);
        int operable = CountOperableEngines();

        // Nuclear Option Unity LH (+X right): inputs.pitch > 0 is NOSE DOWN, inputs.pitch < 0 is NOSE UP.
        // Negate inputs.pitch when feeding Ch56TandemMixerMath (which uses +pitchInput = nose UP -> +fwd / -aft collective).
        Ch56RotorMixOutput mix = Ch56TandemMixerMath.ComputeMix(
            -shaftInputs.pitch * 0.75f,
            cgBias,
            operable);

        token.Active = true;
        token.Mixer = this;
        token.Inputs = shaftInputs;
        token.SavedThrottle = shaftInputs.throttle;
        token.IsForward = isFwd;

        float collDelta = isFwd ? mix.FwdCollectiveDelta : mix.AftCollectiveDelta;
        shaftInputs.throttle = Mathf.Clamp(shaftInputs.throttle + collDelta, 0f, 1.1f);
        return token;
    }

    internal void EndRotorPhysicsStep(RotorShaft shaft, in Ch56RotorMixToken token)
    {
        if (!token.Active) return;
        if (token.Inputs != null)
        {
            token.Inputs.throttle = token.SavedThrottle;
        }

        if (shaft == null || aircraft == null || aircraft.disabled || aircraft.remoteSim || shaft.detached) return;
        if (shaft.unitPart == null || shaft.unitPart.rb == null || aircraft.rb == null) return;

        // Neutralize parasitic differential-collective reaction torque across the synchronized tandem drive shaft
        // whenever BOTH counter-rotating shafts are intact: RotorShaft.FixedUpdate injects
        // (torqueFromEngine * dirMult * -up) right before RotorPhysics(); cancelling it on the same physics tick
        // eliminates nose-down cruise yaw pirouettes and hover yaw drift while preserving realistic spin if a rotor detaches.
        if (aircraft.LocalSim && forwardShaft != null && aftShaft != null &&
            !forwardShaft.detached && !aftShaft.detached)
        {
            int dirMult = shaft.turnDirection == RotorShaft.TurnDirection.anticlockwise ? -1 : 1;
            float shaftTorque = shaft.GetTorque();
            if (Mathf.Abs(shaftTorque) > 1e-3f)
                shaft.unitPart.rb.AddTorque(shaft.transform.up * (shaftTorque * dirMult), ForceMode.Force);
        }

        // Restore physical tandem rotor hub lever-arm torque when Aircraft.SetSimplePhysics merges AeroParts onto root RB.
        if (shaft.unitPart.rb != aircraft.rb) return;

        Vector3 liftForce = shaft.transform.up * shaft.currentThrust;
        Vector3 leverArm = shaft.transform.position - aircraft.rb.worldCenterOfMass;
        Vector3 moment = Vector3.Cross(leverArm, liftForce);
        if (moment.sqrMagnitude > 1e-4f)
            aircraft.rb.AddTorque(moment, ForceMode.Force);
    }
}
