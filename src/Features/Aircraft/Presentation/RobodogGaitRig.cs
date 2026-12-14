using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Pure client-side MonoBehaviour (NEVER NetworkBehaviour) driving Q-UGV-4 Fenrir's 16 articulated leg joints
/// ({FL,FR,RL,RR}_{Abduct,Hip,Knee,Paw}), chassis bob/pitch/roll, whip antennas, recoil crouch, and disabled collapse.
/// Gated on Unit.displayDetail with step-plant-only terrain raycasts in Full detail tier and zero CPU in batch mode.
/// </summary>
internal sealed class RobodogGaitRig : MonoBehaviour
{
    private const float AntennaStowDeg = -82f;
    private const float RecoilDecayRate = 4.5f;
    private const float CollapseRate = 1.4f;
    private const float VelSmoothRate = 10f;
    private const float GroundSmoothRate = 14f;
    private const float MaxGroundOffset = 0.22f;

    private struct LegRig
    {
        public RigJoint Abduct;
        public RigJoint Hip;
        public RigJoint Knee;
        public RigJoint Paw;
        public Transform HipSocket;
        public float GroundOffsetY;
        public float TargetGroundOffsetY;
        public bool WasInStance;

        public bool Valid => Hip.Valid || Knee.Valid;
    }

    private static readonly string[] SpecPrefixes = { "FL", "FR", "RL", "RR" };

    private GroundVehicle vehicle;
    private Gun gun;
    private Transform bodyRoot;
    private Vector3 bodyRestPos;
    private Quaternion bodyRestRot;
    private Vector3 bodyUpPerMetre;
    private Quaternion bodyFrame;
    private RigJoint antennaL, antennaR;
    private readonly LegRig[] legs = new LegRig[4];
    private bool bound;
    private bool hasAnyLeg;
    private bool externalMode;
    private bool appliedLowNeutral;

    private Vector3 prevPos;
    private Quaternion prevRot;
    private bool hasMotionSample;
    private float smoothForwardSpeed;
    private float smoothYawRate;
    private float cyclePhase;
    private float recoil01;
    private float seenLastFired = float.NegativeInfinity;
    private float collapse01;

    private void Awake()
    {
        vehicle = GetComponent<GroundVehicle>();
        gun = GetComponentInChildren<Gun>(true);
        externalMode = vehicle == null;
        BindIfNeeded();
    }

    private void OnEnable()
    {
        hasMotionSample = false;
        smoothForwardSpeed = 0f;
        smoothYawRate = 0f;
        appliedLowNeutral = false;
        if (vehicle != null) FenrirScoutService.RegisterActive(vehicle);
    }

    private void OnDisable()
    {
        if (vehicle != null) FenrirScoutService.UnregisterActive(vehicle);
    }

    private void OnDestroy()
    {
        if (vehicle != null) FenrirScoutService.UnregisterActive(vehicle);
    }

    /// <summary>
    /// Attaches or binds a passive RobodogGaitRig to an air-dropped Fenrir Payload visual driven by HadrianVisuals.
    /// </summary>
    internal static RobodogGaitRig AttachExternal(Transform payloadRoot)
    {
        if (payloadRoot == null) return null;
        if (!payloadRoot.TryGetComponent(out RobodogGaitRig rig))
            rig = payloadRoot.gameObject.AddComponent<RobodogGaitRig>();
        rig.externalMode = true;
        rig.BindIfNeeded();
        return rig;
    }

    /// <summary>
    /// One-shot static pose helper for stowed hardpoint/bay/pallet mount templates without leaving an active script behind.
    /// </summary>
    internal static void ApplyStaticPose(Transform visualRoot, in RobodogPose pose)
    {
        if (visualRoot == null) return;
        Transform[] parts = visualRoot.GetComponentsInChildren<Transform>(true);
        Transform body = FindNamed(parts, "ChassisBody");
        if (body != null)
        {
            BodyFrame(body, visualRoot, out Vector3 upPerMetre, out Quaternion frame);
            PoseBody(body, body.localPosition, body.localRotation, upPerMetre, frame, pose);
        }
        Vector3 forward = visualRoot.forward;
        Vector3 pitchAxis = -visualRoot.right;
        Vector3 antennaAxis = visualRoot.right;

        RigJoint antL = RigJoint.Of(FindNamed(parts, "AntennaL"), antennaAxis);
        RigJoint antR = RigJoint.Of(FindNamed(parts, "AntennaR"), antennaAxis);
        float antDeg = AntennaStowDeg * (1f - Mathf.Clamp01(pose.AntennaDeploy));
        antL.Turn(antDeg);
        antR.Turn(antDeg);

        for (int i = 0; i < 4; i++)
        {
            LegRig leg = BindLeg(parts, i, forward, pitchAxis);
            ApplyLeg(ref leg, pose.Leg((RobodogLeg)i));
        }
    }

    internal void ApplyExternalPose(in RobodogPose pose)
    {
        BindIfNeeded();
        if (!hasAnyLeg && bodyRoot == null) return;
        ApplyPose(pose);
    }

    private void BindIfNeeded()
    {
        if (bound) return;
        bound = true;

        Transform searchRoot = transform.Find("FenrirVisual");
        if (searchRoot == null) searchRoot = transform;

        Transform[] parts = searchRoot.GetComponentsInChildren<Transform>(true);
        bodyRoot = FindNamed(parts, "ChassisBody");
        if (bodyRoot != null)
        {
            bodyRestPos = bodyRoot.localPosition;
            bodyRestRot = bodyRoot.localRotation;
            BodyFrame(bodyRoot, transform, out bodyUpPerMetre, out bodyFrame);
        }

        // Exact Unity left-handed axes verified against cross-product Rodrigues formula:
        //   +forward: rotates downward thigh (0,-1,0) toward +X (abduction right)
        //   -right:   rotates downward thigh (0,-1,0) toward +Z (pitch forward)
        //   +right:   negative angle folds upward antenna (0,+1,0) aft toward -Z
        Vector3 forward = transform.forward;
        Vector3 pitchAxis = -transform.right;
        Vector3 antennaAxis = transform.right;

        antennaL = RigJoint.Of(FindNamed(parts, "AntennaL"), antennaAxis);
        antennaR = RigJoint.Of(FindNamed(parts, "AntennaR"), antennaAxis);

        hasAnyLeg = false;
        for (int i = 0; i < 4; i++)
        {
            legs[i] = BindLeg(parts, i, forward, pitchAxis);
            if (legs[i].Valid) hasAnyLeg = true;
        }

        if (hasAnyLeg && !externalMode)
            ApplyPose(RobodogGaitDomain.NeutralPose());
    }

    private static LegRig BindLeg(Transform[] parts, int legIndex, Vector3 abductAxis, Vector3 pitchAxis)
    {
        string p = SpecPrefixes[legIndex];
        Transform abduct = FindAny(parts, p + "_Abduct", "HipRoll_" + p);
        Transform hip = FindAny(parts, p + "_Hip", "HipPitch_" + p);
        Transform knee = FindAny(parts, p + "_Knee", "KneePitch_" + p);
        Transform paw = FindAny(parts, p + "_Paw", "AnklePitch_" + p);

        return new LegRig
        {
            Abduct = RigJoint.Of(abduct, abductAxis),
            Hip = RigJoint.Of(hip, pitchAxis),
            Knee = RigJoint.Of(knee, pitchAxis),
            Paw = RigJoint.Of(paw, pitchAxis),
            HipSocket = hip != null ? hip : abduct,
        };
    }

    private static Transform FindAny(Transform[] parts, string primary, string alternate)
    {
        Transform found = FindNamed(parts, primary);
        return found != null ? found : FindNamed(parts, alternate);
    }

    private void LateUpdate()
    {
        if (externalMode || vehicle == null || !hasAnyLeg) return;

        GaitDetailTier tier = RobodogGaitDomain.DetailTier(vehicle.displayDetail, Application.isBatchMode);
        if (tier == GaitDetailTier.Off) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (vehicle.disabled)
        {
            collapse01 = Mathf.MoveTowards(collapse01, 1f, dt * CollapseRate);
            ApplyPose(RobodogGaitDomain.CollapsedPose(collapse01));
            if (collapse01 >= 1f) enabled = false;
            return;
        }

        if (tier == GaitDetailTier.Low)
        {
            if (!appliedLowNeutral)
            {
                appliedLowNeutral = true;
                ApplyPose(RobodogGaitDomain.NeutralPose());
            }
            return;
        }
        appliedLowNeutral = false;

        SampleMotion(dt);
        UpdateRecoil(dt);

        bool stepping = RobodogGaitDomain.ShouldStep(smoothForwardSpeed, smoothYawRate);
        if (stepping)
        {
            float hz = RobodogGaitDomain.TrotFrequencyHz(smoothForwardSpeed, smoothYawRate);
            cyclePhase = Mathf.Repeat(cyclePhase + dt * hz, 1f);
        }

        UpdateGroundProbes(tier == GaitDetailTier.Full, dt);

        float slopePitch = ComputeChassisSlopePitch();
        RobodogPose pose = RobodogGaitDomain.EvaluateTrot(
            cyclePhase,
            smoothForwardSpeed,
            smoothYawRate,
            recoil01,
            legs[0].GroundOffsetY,
            legs[1].GroundOffsetY,
            legs[2].GroundOffsetY,
            legs[3].GroundOffsetY,
            slopePitch);

        ApplyPose(pose);
    }

    private void SampleMotion(float dt)
    {
        Vector3 pos = transform.position;
        Quaternion rot = transform.rotation;
        if (!hasMotionSample)
        {
            hasMotionSample = true;
            prevPos = pos;
            prevRot = rot;
            return;
        }

        Vector3 velWorld = (pos - prevPos) / dt;
        float rawForward = Vector3.Dot(velWorld, transform.forward);
        if (!float.IsFinite(rawForward)) rawForward = 0f;
        rawForward = Mathf.Clamp(rawForward, -RobodogGaitDomain.TopSpeedMps * 1.4f, RobodogGaitDomain.TopSpeedMps * 1.4f);

        Vector3 prevFwd = Vector3.ProjectOnPlane(prevRot * Vector3.forward, Vector3.up);
        Vector3 currFwd = Vector3.ProjectOnPlane(rot * Vector3.forward, Vector3.up);
        float rawYaw = prevFwd.sqrMagnitude > 1e-4f && currFwd.sqrMagnitude > 1e-4f
            ? Vector3.SignedAngle(prevFwd, currFwd, Vector3.up) * Mathf.Deg2Rad / dt
            : 0f;
        if (!float.IsFinite(rawYaw)) rawYaw = 0f;
        rawYaw = Mathf.Clamp(rawYaw, -3f, 3f);

        float blend = 1f - Mathf.Exp(-VelSmoothRate * dt);
        smoothForwardSpeed = Mathf.Lerp(smoothForwardSpeed, rawForward, blend);
        smoothYawRate = Mathf.Lerp(smoothYawRate, rawYaw, blend);

        prevPos = pos;
        prevRot = rot;
    }

    private void UpdateRecoil(float dt)
    {
        if (gun != null && gun.lastFired > seenLastFired)
        {
            if (seenLastFired > float.NegativeInfinity) recoil01 = 1f;
            seenLastFired = gun.lastFired;
        }
        if (recoil01 > 0f) recoil01 = Mathf.MoveTowards(recoil01, 0f, dt * RecoilDecayRate);
    }

    /// <summary>
    /// Fires at most ONE short downward terrain raycast per leg ONLY on step-plant transitions in Full detail tier.
    /// Zero raycasts in Medium or Low tiers.
    /// </summary>
    private void UpdateGroundProbes(bool fullDetail, float dt)
    {
        float smooth = 1f - Mathf.Exp(-GroundSmoothRate * dt);
        for (int i = 0; i < 4; i++)
        {
            RobodogLeg legId = (RobodogLeg)i;
            bool inStance = Mathf.Repeat(cyclePhase + RobodogGaitDomain.TrotPhaseOffset(legId), 1f) >= 0.5f;
            if (fullDetail)
            {
                if (!legs[i].WasInStance && inStance && legs[i].HipSocket != null)
                {
                    Vector3 hipPos = legs[i].HipSocket.position;
                    Vector3 origin = hipPos + Vector3.up * 0.25f;
                    if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 1.6f, (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                    {
                        float actualDrop = hipPos.y - hit.point.y;
                        float delta = RobodogGaitDomain.StandingHipHeight - actualDrop;
                        legs[i].TargetGroundOffsetY = Mathf.Clamp(delta, -MaxGroundOffset, MaxGroundOffset);
                    }
                    else
                    {
                        legs[i].TargetGroundOffsetY = 0f;
                    }
                }
            }
            else
            {
                legs[i].TargetGroundOffsetY = 0f;
            }

            legs[i].WasInStance = inStance;
            legs[i].GroundOffsetY = Mathf.Lerp(legs[i].GroundOffsetY, legs[i].TargetGroundOffsetY, smooth);
        }
    }

    private float ComputeChassisSlopePitch()
    {
        Vector3 fwd = transform.forward;
        return Mathf.Clamp(Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg, -35f, 35f);
    }

    private void ApplyPose(in RobodogPose pose)
    {
        if (bodyRoot != null)
            PoseBody(bodyRoot, bodyRestPos, bodyRestRot, bodyUpPerMetre, bodyFrame, pose);

        float antDeg = AntennaStowDeg * (1f - Mathf.Clamp01(pose.AntennaDeploy));
        antennaL.Turn(antDeg);
        antennaR.Turn(antDeg);

        for (int i = 0; i < 4; i++)
            ApplyLeg(ref legs[i], pose.Leg((RobodogLeg)i));
    }

    // The bundle art sits under an FBX root turned 90 deg and scaled 100x: express the rig root's up (per metre) and
    // its frame in the body's parent, so the bob stays in metres and pitch/roll stay about the dog's own axes.
    private static void BodyFrame(Transform body, Transform root, out Vector3 upPerMetre, out Quaternion frame)
    {
        Transform parent = body.parent != null ? body.parent : root;
        upPerMetre = parent.InverseTransformVector(root.up);
        frame = Quaternion.Inverse(parent.rotation) * root.rotation;
    }

    private static void PoseBody(Transform body, Vector3 restPos, Quaternion restRot, Vector3 upPerMetre, Quaternion frame, in RobodogPose pose)
    {
        body.localPosition = restPos + upPerMetre * pose.BodyBobY;
        body.localRotation = frame * Quaternion.Euler(pose.BodyPitchDeg, 0f, pose.BodyRollDeg) * Quaternion.Inverse(frame) * restRot;
    }

    private static void ApplyLeg(ref LegRig leg, LegJointAngles angles)
    {
        leg.Abduct.Turn(angles.AbductDeg);
        leg.Hip.Turn(angles.HipPitchDeg);
        leg.Knee.Turn(angles.KneePitchDeg);
        leg.Paw.Turn(angles.PawPitchDeg);
    }

    private static Transform FindNamed(Transform[] parts, string targetName)
    {
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != null && parts[i].name == targetName) return parts[i];
        return null;
    }
}
