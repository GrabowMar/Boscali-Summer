using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class Kr37Propulsion : MonoBehaviour
{
    private const float FoldRatePerSec = 0.55f;
    private const float MaxSwivelAirspeed = 139f;
    private const float SwivelRate = 1.6f;
    private const float LiftDoorRate = 3f;
    private const float LiftDrag = 8f; // newtons per unit of air density and speed squared, as the game counts it: 10 on the FS-20
    private const float ForwardTransitionEndSpeed = 85f;
    private const float LouvresOpenDeg = 55f;
    private const float LiftDoorsOpenDeg = 82f;
    private const float LiftVanesDeflectDeg = 18f;
    private const float FanMaxRpmSpeed = 1440f;
    private const float ParasiticDuctLossN = 4300f; // 5% of 86 kN dry per engine -> activates Turbojet hover AB lockout

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Turbojet[] engines;
    [SerializeField] private JetNozzle[] nozzles;
    [SerializeField] private Transform[] seg1Bearings;
    [SerializeField] private Transform[] seg2Bearings;
    [SerializeField] private Transform[] seg3Bearings;
    [SerializeField] private Transform[] nozzleThrustTransforms;
    [SerializeField] private Transform[] liftFanRotors;
    [SerializeField] private Transform[] liftFanThrusts;
    [SerializeField] private Transform[] liftLouvres;
    [SerializeField] private Transform[] liftDoors;
    [SerializeField] private Transform[] liftVanes;
    [SerializeField] private Transform[] rcsThrusters;
    [SerializeField] private AeroPart liftBay;
    [SerializeField] private AeroPart[] rcsOwners;
    [SerializeField] private Transform wingOutL;
    [SerializeField] private Transform wingOutR;
    [SerializeField] private Transform[] foldPivotsL;
    [SerializeField] private Transform[] foldPivotsR;
    [SerializeField] private ControlSurface aileronL;
    [SerializeField] private ControlSurface aileronR;
    [SerializeField] private float foldSignL = 1f;
    [SerializeField] private float foldSignR = -1f;
    [SerializeField] private Vector3[] nozzleCruiseLocalPos;
    [SerializeField] private Vector3[] nozzleHoverLocalPos;
    [SerializeField] private Transform[] afterburnerFits;
    [SerializeField] private Renderer[] afterburnerFlames;
    [SerializeField] private Renderer[] afterburnerLiners;

    private Quaternion wingOutRestL = Quaternion.identity;
    private Quaternion wingOutRestR = Quaternion.identity;
    private Quaternion[] seg1Rest = { Quaternion.identity, Quaternion.identity };
    private Quaternion[] seg2Rest = { Quaternion.identity, Quaternion.identity };
    private Quaternion[] seg3Rest = { Quaternion.identity, Quaternion.identity };
    private Vector3 centerOfMassLocal;
    private float lastCoMTime = -10f;
    private float swivelPos;
    private float doorPos;
    private float wingFoldFraction;
    private bool targetWingFolded;
    private string cachedFoldBlock;
    private Vector3 manualCommand;
    private bool hasManualCommand;
    private bool transitioningForward;
    private SwivelDuctSystem registeredSwivel;
    private AircraftThrustFx thrustFx;
    private readonly float[] visualAbAmount = new float[2];
    private float avgRpmRatio;
    private float avgThrustRatio;
    private float lastRcsScale;
    private float lastRcsPitch;
    private float lastRcsRoll;
    private float lastRcsYaw;
    private bool hasRcsActive;

    // The Turbojet and SwivelDuctSystem patches run for every stock jet each tick; these maps spare them reflection and GetComponent.
    internal static readonly Dictionary<Turbojet, Kr37Propulsion> Jets = new Dictionary<Turbojet, Kr37Propulsion>();
    internal static readonly Dictionary<SwivelDuctSystem, Kr37Propulsion> Swivels = new Dictionary<SwivelDuctSystem, Kr37Propulsion>();

    internal Aircraft Owner => aircraft;

    public float NozzleAngleDeg => swivelPos * 90f;
    public float SwivelPosition => swivelPos;
    public bool LiftDoorsOpen => doorPos > 0.5f;
    public float LiftDoorPosition => doorPos;
    public float LiftLouvrePosition => swivelPos;
    public bool AfterburnerLocked
    {
        get
        {
            if (aircraft == null) return false;
            ControlInputs inp = aircraft.GetInputs();
            return inp != null && Kr37Domain.IsAfterburnerLockedOut(inp.customAxis1);
        }
    }
    public bool WingFolded => targetWingFolded;
    public float WingFoldFraction => wingFoldFraction;
    public string WingFoldBlockedReason => cachedFoldBlock;
    public float AvgRpmRatio => avgRpmRatio;
    public float AvgThrustRatio => avgThrustRatio;
    public float GetEngineThrustRatio(int idx) => engines != null && idx >= 0 && idx < engines.Length && engines[idx] != null ? engines[idx].GetThrustRatio() : 0f;
    public float GetEngineRpmRatio(int idx) => engines != null && idx >= 0 && idx < engines.Length && engines[idx] != null ? engines[idx].GetRPMRatio() : 0f;
    public bool IsEngineAlive(int idx) => engines != null && idx >= 0 && idx < engines.Length && engines[idx] != null && engines[idx].isActiveAndEnabled;
    public float GetVisualAfterburner(int idx) => idx >= 0 && idx < visualAbAmount.Length ? visualAbAmount[idx] : 0f;
    internal bool VerticalSelected => aircraft != null && aircraft.GetInputs() is ControlInputs inputs && inputs.customAxis1 < 0.5f;
    internal bool VectoringBlocked => !VerticalSelected && aircraft != null && aircraft.speed > MaxSwivelAirspeed;

    private static object cachedModeManual;
    private static object cachedModeForward;
    private SwivelDuctSystem cachedSwivel;

    internal void ToggleVectoring()
    {
        if (aircraft == null || !aircraft.LocalSim || aircraft.disabled || VectoringBlocked) return;
        if (cachedSwivel == null) cachedSwivel = GetComponent<SwivelDuctSystem>();
        if (cachedSwivel == null || GameRefs.AircraftRefs.SwivelMode == null) return;
        bool vertical = !VerticalSelected;
        if (!vertical && aircraft.IsAutoHoverEnabled()) aircraft.GetControlsFilter().ToggleAutoHover();
        // Manual keeps the requested vector on the runway and hands subsequent axis movement back to the pilot.
        cachedModeManual ??= Enum.Parse(GameRefs.AircraftRefs.SwivelMode.FieldType, "Manual");
        cachedModeForward ??= Enum.Parse(GameRefs.AircraftRefs.SwivelMode.FieldType, "Forward");
        GameRefs.AircraftRefs.SwivelMode.SetValue(cachedSwivel, vertical ? cachedModeManual : cachedModeForward);
        SetCustomAxis1(vertical ? 0f : 1f);
    }

    public void SetCustomAxis1(float value)
    {
        if (aircraft == null) return;
        ControlInputs inp = aircraft.GetInputs();
        if (inp != null) inp.customAxis1 = Mathf.Clamp(value, 0f, 1f);
    }

    public bool SetWingFold(bool folded)
    {
        if (aircraft == null) return false;
        RefreshFoldBlock();
        if (folded && !string.IsNullOrEmpty(cachedFoldBlock)) return false;
        if (targetWingFolded == folded) return true;
        targetWingFolded = folded;
        Kr37Net.SendIntent(aircraft, Kr37Net.FoldAction, folded ? (byte)1 : (byte)0);
        return true;
    }

    internal void ToggleWingFold() => SetWingFold(!targetWingFolded);

    internal void ApplyAuthoritativeWingFold(bool folded)
    {
        if (folded)
        {
            RefreshFoldBlock();
            if (!string.IsNullOrEmpty(cachedFoldBlock)) return;
        }
        targetWingFolded = folded;
    }

    internal void ApplyRemoteWingFold(bool folded) => targetWingFolded = folded;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (wingOutL != null) wingOutRestL = wingOutL.localRotation;
        if (wingOutR != null) wingOutRestR = wingOutR.localRotation;
        CacheBearingRest(seg1Bearings, seg1Rest);
        CacheBearingRest(seg2Bearings, seg2Rest);
        CacheBearingRest(seg3Bearings, seg3Rest);
        if (aircraft != null) aircraft.onSpawnedInPosition += ClearTheShelter;
    }

    /// <summary>How far past a small shelter's exit this long airframe starts.</summary>
    internal const float ShelterApronM = 42f;

    internal static bool IsShelter(Hangar hangar) =>
        hangar != null && hangar.name.StartsWith("shelter", StringComparison.OrdinalIgnoreCase);

    // The game puts a joined pilot's aircraft back at the hangar's own spawn point, undoing the host's apron start.
    private void ClearTheShelter()
    {
        if (GameAccess.IsServer() || !IsShelter(aircraft.NetworkspawningHangar) || aircraft.rb == null) return;
        Vector3 at = transform.position + Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized * ShelterApronM;
        transform.position = at;
        aircraft.rb.position = at;
        aircraft.rb.MovePosition(at);
    }

    private void Start()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        InstallThrustFx();
    }

    private void InstallThrustFx()
    {
        int rearCount = 2;
        int fanCount = liftFanThrusts != null ? liftFanThrusts.Length : 0;
        int rcsCount = rcsThrusters != null ? rcsThrusters.Length : 0;
        int total = rearCount + fanCount + rcsCount;
        var specs = new List<AircraftThrustEmitterSpec>(total);

        // Enable Core (soft-bordered shock-diamond train) + Glow (inner liner); keep Outer/Noise tube
        // (opaque noise border) and HeatShimmer (wide distortion quads) off to avoid a flat white curtain.
        AircraftThrustProfile rearProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StovlReheatVector)
            .WithScale(0.95f)
            .WithPlumeEnabled(core: true, outer: false, glow: true, shimmer: false)
            .WithTint(
                coreAb: new AircraftThrustColor(1.00f, 0.72f, 0.28f),
                plumeAb: new AircraftThrustColor(1.00f, 0.50f, 0.16f),
                glow: new AircraftThrustColor(1.00f, 0.42f, 0.12f))
            .WithLowIrFloor(0f);

        for (int i = 0; i < 2; i++)
        {
            Transform anchor = afterburnerFits != null && i < afterburnerFits.Length && afterburnerFits[i] != null
                ? afterburnerFits[i]
                : (nozzleThrustTransforms != null && i < nozzleThrustTransforms.Length ? nozzleThrustTransforms[i] : null);
            if (anchor == null) continue;
            Renderer glow = afterburnerLiners != null && i < afterburnerLiners.Length ? afterburnerLiners[i] : null;
            Renderer ab = afterburnerFlames != null && i < afterburnerFlames.Length ? afterburnerFlames[i] : null;
            specs.Add(AircraftThrustEmitterSpec.Create(
                anchor,
                rearProfile,
                groupId: i,
                scale: 1f,
                externalGlowRenderer: glow,
                externalAfterburnerRenderer: ab));
        }

        if (liftFanThrusts != null && liftFanThrusts.Length > 0)
        {
            AircraftThrustProfile fanProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StovlReheatVector)
                .WithPlumeEnabled(false, false, false, false)
                .WithWashRing(true, 1.25f)
                .WithLowIrFloor(0f);
            for (int i = 0; i < liftFanThrusts.Length; i++)
            {
                Transform ft = liftFanThrusts[i];
                if (ft == null) continue;
                specs.Add(AircraftThrustEmitterSpec.Create(
                    ft,
                    fanProfile,
                    groupId: 2,
                    scale: 1f,
                    localOffset: new Vector3(0f, 0f, -0.22f)));
            }
        }

        if (rcsThrusters != null && rcsThrusters.Length > 0)
        {
            AircraftThrustProfile rcsProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StovlReheatVector)
                .WithPlumeEnabled(false, false, false, false)
                .WithWashRing(true, 0.45f)
                .WithLowIrFloor(0f);
            for (int i = 0; i < rcsThrusters.Length; i++)
            {
                Transform rt = rcsThrusters[i];
                if (rt == null) continue;
                specs.Add(AircraftThrustEmitterSpec.Create(
                    rt,
                    rcsProfile,
                    groupId: 3 + i,
                    scale: 1f));
            }
        }

        if (specs.Count > 0)
            thrustFx = AircraftThrustFx.Install(aircraft, specs.ToArray(), autoSampleThrottle: false);
    }

    private static void CacheBearingRest(Transform[] bearings, Quaternion[] dest)
    {
        if (bearings == null) return;
        for (int i = 0; i < bearings.Length && i < dest.Length; i++)
        {
            if (bearings[i] != null) dest[i] = bearings[i].localRotation;
        }
    }

    private void OnEnable()
    {
        if (!Kr37Net.Active.Contains(this)) Kr37Net.Active.Add(this);
        if (engines != null)
            foreach (Turbojet jet in engines)
                if (jet != null) Jets[jet] = this;
        if (TryGetComponent(out registeredSwivel)) Swivels[registeredSwivel] = this;
    }

    private void OnDisable()
    {
        Kr37Net.Active.Remove(this);
        // An engine can be destroyed with its debris first; a destroyed key still removes by instance id.
        if (engines != null)
            foreach (Turbojet jet in engines)
                if (!ReferenceEquals(jet, null)) Jets.Remove(jet);
        if (!ReferenceEquals(registeredSwivel, null)) Swivels.Remove(registeredSwivel);
        registeredSwivel = null;
        hasRcsActive = false;
    }

    private void Update()
    {
        if (aircraft == null) return;
        RefreshFoldBlock();

        ControlInputs inp = aircraft.GetInputs();
        float throttle = inp != null ? inp.throttle : 0f;
        bool airborne = Kr37Domain.AirborneForWingFold(aircraft.radarAlt);
        if (Kr37Domain.ShouldAutoUnfold(targetWingFolded, airborne, aircraft.gearDeployed, throttle, aircraft.speed))
        {
            // A client-flown aircraft is remote-simulated on the host. Keep the late-join snapshot in sync.
            if (GameAccess.IsServer())
            {
                targetWingFolded = false;
                Kr37Net.Broadcast(aircraft);
            }
            else if (aircraft.LocalSim && GameManager.IsLocalAircraft(aircraft)) SetWingFold(false);
        }

        float target = targetWingFolded ? 1f : 0f;
        if (!Mathf.Approximately(wingFoldFraction, target))
        {
            wingFoldFraction = Mathf.MoveTowards(wingFoldFraction, target, FoldRatePerSec * Time.deltaTime);
            ApplyWingFoldVisual();
        }

        bool lockAilerons = wingFoldFraction > 0.05f;
        if (aileronL != null) aileronL.SetLocked(lockAilerons);
        if (aileronR != null) aileronR.SetLocked(lockAilerons);
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.deltaTime;

        float sumRpm = 0f;
        float sumThrust = 0f;
        int liveCount = 0;
        if (engines != null)
        {
            for (int i = 0; i < engines.Length; i++)
            {
                Turbojet jet = engines[i];
                if (jet == null) continue;
                sumRpm += jet.GetRPMRatio();
                sumThrust += jet.GetThrustRatio();
                liveCount++;
            }
        }
        avgRpmRatio = liveCount > 0 ? sumRpm / liveCount : 0f;
        avgThrustRatio = liveCount > 0 ? sumThrust / liveCount : 0f;

        if (!Application.isBatchMode && !GameManager.IsHeadless && doorPos > 0.005f && liftFanRotors != null)
        {
            float spinDelta = FanMaxRpmSpeed * avgRpmRatio * dt;
            for (int i = 0; i < liftFanRotors.Length; i++)
            {
                if (liftFanRotors[i] != null) liftFanRotors[i].Rotate(Vector3.up, spinDelta, Space.Self);
            }
        }

        if (thrustFx == null || Application.isBatchMode || GameManager.IsHeadless) return;

        ControlInputs inp = aircraft.GetInputs();
        float throttle = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        bool dead = aircraft.disabled || !aircraft.Ignition;
        bool abLocked = inp != null && Kr37Domain.IsAfterburnerLockedOut(inp.customAxis1);

        for (int i = 0; i < 2; i++)
        {
            Turbojet jet = engines != null && i < engines.Length ? engines[i] : null;
            JetNozzle nozzle = nozzles != null && i < nozzles.Length ? nozzles[i] : null;
            bool alive = jet != null && jet.isActiveAndEnabled;
            float rpm = alive ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            float abTarget = 0f;
            if (!dead && alive && !abLocked)
            {
                float nativeAb = AircraftThrustFx.ReadNativeAfterburner(nozzle, out bool hasNativeStage);
                if (hasNativeStage)
                    abTarget = nativeAb;
                else if (rpm > 0.85f && throttle > 0.95f)
                    abTarget = Mathf.Clamp01((throttle - 0.95f) / 0.05f);
            }
            float rate = abTarget > visualAbAmount[i] ? 8.0f : 4.5f;
            visualAbAmount[i] = Mathf.MoveTowards(visualAbAmount[i], abTarget, rate * dt);

            thrustFx.SetGroup(i, new AircraftThrustInput(
                throttle: alive ? throttle : 0f,
                afterburner: visualAbAmount[i],
                rpmRatio: rpm,
                airDensity: 0f,
                suppression: 1f,
                powerFactor: alive ? 1f : 0f,
                isShutDown: dead || !alive));
        }

        bool liftBayLost = Lost(liftBay);
        float groundT = 1f - Mathf.Clamp01(aircraft.radarAlt / 20f);
        float washLevel = !dead && !liftBayLost ? Mathf.Clamp01(doorPos * avgRpmRatio) : 0f;
        float washBoost = washLevel * (1f + 0.35f * groundT);
        thrustFx.SetGroupScale(2, Mathf.Lerp(0.80f, 1.32f, groundT));
        thrustFx.SetGroup(2, new AircraftThrustInput(
            throttle: Mathf.Clamp01(washBoost),
            afterburner: 0f,
            rpmRatio: washLevel,
            airDensity: 0f,
            suppression: Mathf.Clamp01(washLevel * 1.15f),
            powerFactor: doorPos > 0.01f && !liftBayLost ? 1f : 0f,
            isShutDown: dead || doorPos <= 0.01f || liftBayLost));

        if (rcsThrusters != null)
        {
            float baseRcs = !dead && hasRcsActive ? lastRcsScale : 0f;
            FeedRcsWash(3, 0, Mathf.Abs(lastRcsPitch) * baseRcs);
            FeedRcsWash(4, 1, Mathf.Max(0f, lastRcsRoll) * baseRcs);
            FeedRcsWash(5, 2, Mathf.Max(0f, -lastRcsRoll) * baseRcs);
            FeedRcsWash(6, 3, Mathf.Max(0f, lastRcsYaw) * baseRcs);
            FeedRcsWash(7, 4, Mathf.Max(0f, -lastRcsYaw) * baseRcs);
        }
    }

    private void FeedRcsWash(int groupId, int rcsIdx, float level)
    {
        bool lost = RcsLost(rcsIdx);
        float v = !lost ? Mathf.Clamp01(level) : 0f;
        bool active = v > 0.04f;
        thrustFx.SetGroup(groupId, new AircraftThrustInput(
            throttle: v,
            afterburner: 0f,
            rpmRatio: v,
            airDensity: 0f,
            suppression: v,
            powerFactor: active ? 1f : 0f,
            isShutDown: !active));
    }

    private void RefreshFoldBlock()
    {
        if (aircraft == null) { cachedFoldBlock = "UNAVAILABLE"; return; }
        bool airborne = Kr37Domain.AirborneForWingFold(aircraft.radarAlt);
        cachedFoldBlock = Kr37Domain.EvaluateWingFoldBlock(airborne, aircraft.speed, aircraft.gearDeployed);
    }

    private void ApplyWingFoldVisual()
    {
        float deg = wingFoldFraction * Kr37Domain.WingFoldAngleDeg;
        RotateAttachedPivots(foldPivotsL, wingOutRestL * Quaternion.Euler(0f, 0f, foldSignL * deg));
        RotateAttachedPivots(foldPivotsR, wingOutRestR * Quaternion.Euler(0f, 0f, foldSignR * deg));
    }

    private static void RotateAttachedPivots(Transform[] pivots, Quaternion rotation)
    {
        // All three pivots start in the same frame under aircraft-aligned bodies.
        // Debris retains the fold angle it had when its own part separated.
        foreach (Transform pivot in pivots)
        {
            if (pivot == null || pivot.parent == null ||
                !pivot.parent.TryGetComponent(out AeroPart owner) || owner.IsDetached()) continue;
            pivot.localRotation = rotation;
        }
    }

    internal void CaptureCommand(Vector3 rawInputs)
    {
        manualCommand = rawInputs;
        hasManualCommand = true;
    }

    internal void DriveFixedUpdate(SwivelDuctSystem swivel)
    {
        if (aircraft == null || swivel == null) return;

        if (aircraft.LocalSim && GameRefs.AircraftRefs.SwivelLocalSimFixedUpdateFn != null)
            GameRefs.AircraftRefs.SwivelLocalSimFixedUpdateFn(swivel);

        ControlInputs inputs = aircraft.GetInputs();
        if (inputs == null) { hasRcsActive = false; return; }
        float targetSwivel = Mathf.Clamp01(1f - inputs.customAxis1);
        if (targetSwivel <= 0.02f) targetSwivel = 0f;

        // A fast servo can remove nearly all lift before the wings are flying. Keep partial vector
        // after leaving hover and progressively hand lift back to the wings as forward speed builds.
        if (targetSwivel == 0f && aircraft.speed < MaxSwivelAirspeed && !aircraft.IsLanded())
        {
            float forwardSpeed = aircraft.LocalSim && aircraft.rb != null
                ? Vector3.Dot(aircraft.rb.linearVelocity, Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up).normalized)
                : aircraft.speed;
            transitioningForward = forwardSpeed < ForwardTransitionEndSpeed &&
                (transitioningForward || swivelPos > 0.6f);
            if (transitioningForward)
                targetSwivel = Mathf.Lerp(0.50f, 0f, Mathf.InverseLerp(22f, ForwardTransitionEndSpeed, forwardSpeed));
        }
        else
        {
            transitioningForward = false;
        }

        // Let the doors lead the nozzles on deployment and stay open until the nozzles are nearly horizontal again.
        float targetDoors = targetSwivel > 0f || swivelPos > 0.03f ? 1f : 0f;
        doorPos = Mathf.MoveTowards(doorPos, targetDoors, LiftDoorRate * Time.fixedDeltaTime);
        swivelPos = Mathf.MoveTowards(swivelPos, Mathf.Min(targetSwivel, doorPos), SwivelRate * Time.fixedDeltaTime);
        if (GameRefs.AircraftRefs.SwivelPositionRef != null) GameRefs.AircraftRefs.SwivelPositionRef(swivel) = swivelPos;
        if (GameRefs.AircraftRefs.SwivelPositionPrevRef != null) GameRefs.AircraftRefs.SwivelPositionPrevRef(swivel) = swivelPos;
        if (GameRefs.AircraftRefs.SwivelThrustDoorPositionRef != null) GameRefs.AircraftRefs.SwivelThrustDoorPositionRef(swivel) = doorPos;

        Apply3BsmBearings(swivelPos * 90f, inputs.yaw);
        ApplyMovingPanels(swivelPos);
        ApplyThrustDoors(doorPos);
        // Open doors and downturned nozzles stand in the airstream. Without that nothing slows this jet to its landing speed.
        if (aircraft.LocalSim && swivelPos > 0f && aircraft.rb != null)
        {
            Vector3 air = aircraft.rb.linearVelocity - aircraft.GetWindVelocity();
            aircraft.rb.AddForce(-swivelPos * LiftDrag * aircraft.airDensity * air.magnitude * air);
        }

        StabilizeVtolAttitude(inputs, swivelPos, out float effPitch, out float effRoll, out float effYaw);
        ApplyLiftFans(effPitch, doorPos, swivelPos);
        ApplyRcsThrusters(effPitch, effRoll, effYaw, swivelPos);
    }

    private void StabilizeVtolAttitude(ControlInputs inputs, float swivelAmount, out float effPitch, out float effRoll, out float effYaw)
    {
        effPitch = inputs.pitch;
        effRoll = inputs.roll;
        effYaw = inputs.yaw;
        bool activeTransition = swivelAmount > 0.03f || (aircraft.speed < 48f && doorPos > 0.05f);
        if (!activeTransition || aircraft.rb == null) return;

        Vector3 localAngVel = aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity);

        if (aircraft.IsAutoHoverEnabled())
        {
            // Nuclear Option polarity: inputs.pitch < 0 = nose UP (-localAngVel.x); inputs.roll > 0 = roll RIGHT (-localAngVel.z).
            effPitch = Mathf.Clamp(inputs.pitch - localAngVel.x * 1.4f, -1f, 1f);
            effRoll = Mathf.Clamp(inputs.roll + localAngVel.z * 1.4f, -1f, 1f);
            effYaw = Mathf.Clamp(inputs.yaw - localAngVel.y * 1.5f, -1f, 1f);
            return;
        }

        // The wing surfaces use fly-by-wire's rate corrections. The thrusters need the actual stick
        // position so a centered stick commands level attitude instead of chasing those corrections.
        Vector3 command = hasManualCommand ? manualCommand : new Vector3(inputs.pitch, inputs.yaw, inputs.roll);
        effYaw = Mathf.Clamp(PrecisionStick(command.y) - localAngVel.y * 1.5f, -1f, 1f);
        float bankSin = Vector3.Dot(aircraft.transform.right, Vector3.up);
        float rollStick = PrecisionStick(command.z);
        float targetBankSin = -rollStick * 0.42f;
        effRoll = Mathf.Clamp(rollStick * 0.75f + (bankSin - targetBankSin) * 5.0f + localAngVel.z * 2.2f, -1f, 1f);

        if (aircraft.radarAlt < 0.8f && aircraft.speed < 8f && inputs.throttle < 0.4f) return;

        float pitchSin = Vector3.Dot(aircraft.transform.forward, Vector3.up);
        float noseUpStick = -PrecisionStick(command.x);
        bool vtoMode = !transitioningForward && swivelAmount > 0.6f && aircraft.speed < 35f;
        float targetPitchSin;
        if (transitioningForward)
        {
            targetPitchSin = 0.035f + noseUpStick * 0.12f;
        }
        else if (vtoMode)
        {
            targetPitchSin = noseUpStick * 0.26f;
        }
        else if (!aircraft.gearDeployed)
        {
            // Retain a little neutral climb trim in transition, but let the pilot command nose-down flight.
            targetPitchSin = Mathf.Clamp(0.035f + noseUpStick * 0.26f, -0.23f, 0.26f);
        }
        else if (inputs.customAxis1 > 0.8f && aircraft.speed < 48f && aircraft.radarAlt >= 0.8f)
        {
            // Hold >= +2 deg nose attitude during VTO->Forward transition until wingborne airspeed builds.
            targetPitchSin = Mathf.Clamp(noseUpStick * 0.5f, 0.035f, 0.21f);
        }
        else if (aircraft.radarAlt < 0.5f && aircraft.speed < 36f)
        {
            targetPitchSin = Mathf.Clamp(noseUpStick * 0.15f, 0f, 0.052f);
        }
        else
        {
            targetPitchSin = Mathf.Clamp(noseUpStick * 0.85f, 0.04f, 0.21f); // +2.3..+12.1 deg STO climb attitude
        }
        float posGain = vtoMode ? 3.0f : 2.8f;
        float rateGain = vtoMode ? 2.2f : 1.6f;
        float noseUpErr = (targetPitchSin - pitchSin) * posGain + localAngVel.x * rateGain;
        float pitchFeedForward = transitioningForward ? 0.35f : 1f;
        effPitch = Mathf.Clamp(-noseUpStick * pitchFeedForward - noseUpErr, -1f, 1f);
    }

    private static float PrecisionStick(float input)
    {
        float stick = Mathf.Clamp(input, -1f, 1f);
        return stick * (0.7f + 0.3f * Mathf.Abs(stick));
    }

    private void Apply3BsmBearings(float thetaDeg, float yawInput)
    {
        Kr37Domain.BearingAngles anglesL = Kr37Domain.Compute3BsmAngles(thetaDeg, isPort: true);
        Kr37Domain.BearingAngles anglesR = Kr37Domain.Compute3BsmAngles(thetaDeg, isPort: false);
        Kr37Domain.BearingAngles cruiseL = Kr37Domain.Compute3BsmAngles(0f, isPort: true);
        Kr37Domain.BearingAngles cruiseR = Kr37Domain.Compute3BsmAngles(0f, isPort: false);

        if (seg1Bearings != null)
        {
            if (seg1Bearings.Length > 0 && seg1Bearings[0] != null)
                seg1Bearings[0].localRotation = seg1Rest[0] * Quaternion.AngleAxis(anglesL.Phi1Deg - cruiseL.Phi1Deg, Vector3.forward);
            if (seg1Bearings.Length > 1 && seg1Bearings[1] != null)
                seg1Bearings[1].localRotation = seg1Rest[1] * Quaternion.AngleAxis(anglesR.Phi1Deg - cruiseR.Phi1Deg, Vector3.forward);
        }
        if (seg2Bearings != null)
        {
            if (seg2Bearings.Length > 0 && seg2Bearings[0] != null)
                seg2Bearings[0].localRotation = seg2Rest[0] * Quaternion.AngleAxis(anglesL.Phi2Deg - cruiseL.Phi2Deg, Vector3.forward);
            if (seg2Bearings.Length > 1 && seg2Bearings[1] != null)
                seg2Bearings[1].localRotation = seg2Rest[1] * Quaternion.AngleAxis(anglesR.Phi2Deg - cruiseR.Phi2Deg, Vector3.forward);
        }
        if (seg3Bearings != null)
        {
            float yawDelta = yawInput * 6f;
            if (seg3Bearings.Length > 0 && seg3Bearings[0] != null)
                seg3Bearings[0].localRotation = seg3Rest[0] * Quaternion.AngleAxis((anglesL.Phi3Deg - cruiseL.Phi3Deg) + yawDelta, Vector3.forward);
            if (seg3Bearings.Length > 1 && seg3Bearings[1] != null)
                seg3Bearings[1].localRotation = seg3Rest[1] * Quaternion.AngleAxis((anglesR.Phi3Deg - cruiseR.Phi3Deg) + yawDelta, Vector3.forward);
        }

        // Keep nozzle thrust vectors independent of Nozzleseg3/Turbojet.vectoringTransforms and shift centroid to X_N=15.15 in STO/hover.
        if (nozzleThrustTransforms != null)
        {
            Quaternion nozzleRot = aircraft.transform.rotation * Quaternion.Euler(-thetaDeg, 0f, 0f);
            float centroidT = Mathf.Clamp01(thetaDeg / 32f);
            for (int i = 0; i < nozzleThrustTransforms.Length; i++)
            {
                Transform nt = nozzleThrustTransforms[i];
                if (nt == null) continue;
                if (nozzleCruiseLocalPos != null && nozzleHoverLocalPos != null &&
                    i < nozzleCruiseLocalPos.Length && i < nozzleHoverLocalPos.Length)
                {
                    nt.localPosition = Vector3.Lerp(nozzleCruiseLocalPos[i], nozzleHoverLocalPos[i], centroidT);
                }
                nt.rotation = nozzleRot;
            }
        }
    }

    private void ApplyMovingPanels(float amount)
    {
        if (liftLouvres == null) return;
        Vector3 euler = new Vector3(-amount * LouvresOpenDeg, 0f, 0f);
        for (int i = 0; i < liftLouvres.Length; i++)
        {
            if (liftLouvres[i] != null) liftLouvres[i].localEulerAngles = euler;
        }
    }

    private void ApplyThrustDoors(float doorAmount)
    {
        if (liftDoors != null)
        {
            if (liftDoors.Length > 0 && liftDoors[0] != null)
                liftDoors[0].localEulerAngles = new Vector3(0f, 0f, -doorAmount * LiftDoorsOpenDeg);
            if (liftDoors.Length > 1 && liftDoors[1] != null)
                liftDoors[1].localEulerAngles = new Vector3(0f, 0f, doorAmount * LiftDoorsOpenDeg);
        }
        if (liftVanes != null)
        {
            Vector3 vaneEuler = new Vector3(doorAmount * LiftVanesDeflectDeg, 0f, 0f);
            for (int i = 0; i < liftVanes.Length; i++)
            {
                if (liftVanes[i] != null) liftVanes[i].localEulerAngles = vaneEuler;
            }
        }
    }

    private void ApplyLiftFans(float pitchInput, float doorsOpenAmount, float swivelAmount)
    {
        if (engines == null || engines.Length == 0) return;

        if (doorsOpenAmount <= 0f)
        {
            for (int i = 0; i < engines.Length; i++)
                if (engines[i] != null) engines[i].SetParasiticLoss(0f);
            return;
        }

        if (Time.timeSinceLevelLoad - lastCoMTime >= 0.2f && aircraft.rb != null)
        {
            lastCoMTime = Time.timeSinceLevelLoad;
            // The game's sum over the parts adds their pivots to the centre when they are all one body.
            centerOfMassLocal = aircraft.transform.InverseTransformPoint(aircraft.simplePhysics ? aircraft.rb.worldCenterOfMass : aircraft.GetCenterOfMass());
        }

        float totalRearThrust = 0f;
        float fanAvgRpm = 0f;
        int activeEngines = 0;
        for (int i = 0; i < engines.Length; i++)
        {
            Turbojet jet = engines[i];
            if (jet == null) continue;
            jet.SetParasiticLoss(ParasiticDuctLossN * swivelAmount);
            totalRearThrust += jet.GetThrust();
            fanAvgRpm += jet.GetRPMRatio();
            activeEngines++;
        }
        if (activeEngines > 0) fanAvgRpm /= activeEngines;

        // The fans push aircraft.rb, so a lift bay that has broken away must stop lifting.
        // shortcut: the game checks one part's joint per physics tick (up to 32 ticks late here), push liftBay.rb as SwivelDuctSystem does once a hover sim shows its joint holds the fan load.
        if (!aircraft.LocalSim || liftFanThrusts == null || liftFanThrusts.Length == 0 || aircraft.rb == null || Lost(liftBay)) return;

        // Use the assembled nozzle and fan locations, including the center section extension.
        Vector3 worldCom = aircraft.transform.TransformPoint(centerOfMassLocal);
        float rearMomentX = 0f;
        if (nozzleThrustTransforms != null && nozzleThrustTransforms.Length > 0 && activeEngines > 0)
        {
            float perNozzle = totalRearThrust / nozzleThrustTransforms.Length;
            for (int i = 0; i < nozzleThrustTransforms.Length; i++)
            {
                Transform nt = nozzleThrustTransforms[i];
                if (nt == null) continue;
                Vector3 moment = Vector3.Cross(perNozzle * nt.forward, -(nt.position - worldCom));
                rearMomentX += aircraft.transform.InverseTransformVector(moment).x;
            }
        }

        float sumArmX = 0f;
        for (int i = 0; i < liftFanThrusts.Length; i++)
        {
            Transform ft = liftFanThrusts[i];
            if (ft == null) continue;
            Vector3 moment = Vector3.Cross(ft.forward, -(ft.position - worldCom));
            sumArmX += aircraft.transform.InverseTransformVector(moment).x;
        }

        // Balance pitch moment cleanly: rearMomentX (>0) and sumArmX (<0) share sign relation rearMomentX + F * sumArmX = 0.
        // Nuclear Option pitch polarity: pitchInput < 0 = nose UP -> noseUpInput > 0 adds lift-fan thrust with 20% trim headroom.
        float maxFanN = Kr37Domain.LiftFanThrustKn * 1000f;
        float maxPeakFanN = maxFanN * 1.20f;
        float baseFanForceN = Mathf.Abs(sumArmX) > 0.1f ? Mathf.Clamp(-rearMomentX / sumArmX, 0f, maxFanN) : 0f;
        float noseUpInput = -pitchInput;
        float pitchTrim = doorsOpenAmount * noseUpInput * 15000f * fanAvgRpm;

        for (int i = 0; i < liftFanThrusts.Length; i++)
        {
            Transform ft = liftFanThrusts[i];
            if (ft == null) continue;
            float forceN = Mathf.Clamp(baseFanForceN + pitchTrim, 0f, maxPeakFanN);
            aircraft.rb.AddForceAtPosition(forceN * ft.forward, ft.position);
        }
    }

    private void ApplyRcsThrusters(float pitchCmd, float rollCmd, float yawCmd, float swivelAmount)
    {
        bool transitionRcs = swivelAmount >= 0.05f || (aircraft.speed < 48f && doorPos > 0.05f);
        if (rcsThrusters == null || !transitionRcs || aircraft.speed >= MaxSwivelAirspeed || aircraft.rb == null)
        {
            hasRcsActive = false;
            return;
        }
        float rcsAvgThrust = 0f;
        int count = 0;
        if (engines != null)
        {
            for (int i = 0; i < engines.Length; i++)
            {
                if (engines[i] == null) continue;
                rcsAvgThrust += engines[i].GetThrustRatio();
                count++;
            }
        }
        if (count > 0) rcsAvgThrust /= count;
        float speedBlend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(95f, MaxSwivelAirspeed, aircraft.speed));
        float vectorBlend = Mathf.Clamp01(Mathf.Max(swivelAmount, doorPos * 0.5f) * 1.8f);
        float scale = speedBlend * vectorBlend * Mathf.Clamp01(rcsAvgThrust);
        lastRcsScale = scale;
        lastRcsPitch = pitchCmd;
        lastRcsRoll = rollCmd;
        lastRcsYaw = yawCmd;
        hasRcsActive = scale > 0.02f;
        if (!aircraft.LocalSim) return; // another player's copy only shows the puffs; its owner flies it
        // The wing pair pushes in opposite directions so roll corrections don't add vertical lift.
        ApplyBidirectionalRcs(0, -pitchCmd * 22000f * scale);
        ApplyBidirectionalRcs(1, rollCmd * 16000f * scale);
        ApplyBidirectionalRcs(2, -rollCmd * 16000f * scale);
        ApplySingleRcs(3, yawCmd * 15000f * scale);
        ApplySingleRcs(4, -yawCmd * 15000f * scale);
    }

    private void ApplyBidirectionalRcs(int idx, float signedForceN)
    {
        if (idx >= rcsThrusters.Length || rcsThrusters[idx] == null || RcsLost(idx)) return;
        if (Mathf.Abs(signedForceN) > 1f)
            aircraft.rb.AddForceAtPosition(signedForceN * rcsThrusters[idx].forward, rcsThrusters[idx].position);
    }

    private void ApplySingleRcs(int idx, float signedForceN)
    {
        if (idx >= rcsThrusters.Length || rcsThrusters[idx] == null || RcsLost(idx)) return;
        float force = Mathf.Max(0f, signedForceN);
        if (force > 0f) aircraft.rb.AddForceAtPosition(force * rcsThrusters[idx].forward, rcsThrusters[idx].position);
    }

    // A puffer riding off on a lost radome, boom or wingtip must not push the aircraft.
    private bool RcsLost(int idx) => rcsOwners != null && idx < rcsOwners.Length && Lost(rcsOwners[idx]);

    // IsDetached also covers a break further up, but waits for RpcBreakPart, which a dedicated server never runs itself.
    // shortcut: 0.35 no longer flags the local joint break before that RPC, so an owning client sees a lost puffer one round
    // trip late and a dedicated server never; check the part's joint here if a hover sim shows a lost puffer still pushing.
    private static bool Lost(AeroPart part) => part != null && part.IsDetached();

    internal static void EnforceHoverAfterburnerLockout(Turbojet jet)
    {
        if (jet == null || !Jets.TryGetValue(jet, out Kr37Propulsion prop) || prop == null || prop.aircraft == null) return;
        Aircraft ac = prop.aircraft;
        ControlInputs inp = ac.GetInputs();
        if (inp == null || !Kr37Domain.IsAfterburnerLockedOut(inp.customAxis1)) return;

        if (GameRefs.AircraftRefs.TurbojetAfterburnerOnRef != null)
            GameRefs.AircraftRefs.TurbojetAfterburnerOnRef(jet) = false;
        JetNozzle[] nozzles = GameRefs.AircraftRefs.TurbojetNozzlesRef != null
            ? GameRefs.AircraftRefs.TurbojetNozzlesRef(jet)
            : null;
        if (nozzles != null)
        {
            for (int i = 0; i < nozzles.Length; i++)
            {
                JetNozzle n = nozzles[i];
                if (n == null || n.afterburners == null) continue;
                for (int a = 0; a < n.afterburners.Length; a++)
                {
                    JetNozzle.Afterburner ab = n.afterburners[a];
                    if (ab == null) continue;
                    // Smooth visual decay rather than instant snap while Turbojet.afterburnerOn stays locked false.
                    float next = Mathf.MoveTowards(ab.afterburnerAmount, 0f, 4.5f * Time.fixedDeltaTime);
                    ab.afterburnerAmount = next < 0.005f ? 0f : next;
                }
            }
        }
    }

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;
        Transform root = aircraft.transform;

        Turbojet[] donorJets = aircraft.GetComponentsInChildren<Turbojet>(true);
        if (donorJets == null || donorJets.Length == 0)
            throw new InvalidOperationException("KR-37 donor SmallFighter1 missing Turbojet.");

        Turbojet protoJet = donorJets[0];
        JetNozzle protoNozzle = protoJet.GetComponentInChildren<JetNozzle>(true);

        AeroPart engPartL = ResolveAeroPart(nodes, "BS_KR37_Engine_L", aircraft);
        AeroPart engPartR = ResolveAeroPart(nodes, "BS_KR37_Engine_R", aircraft);
        AeroPart liftBayPart = ResolveAeroPart(nodes, "BS_KR37_LiftBay", aircraft);

        Transform nozTfL = FindNode(nodes, "Nozzle_Thrust_L", engPartL.transform);
        Transform nozTfR = FindNode(nodes, "Nozzle_Thrust_R", engPartR.transform);
        // Reparent Nozzle_Thrust_L/R directly under Engine_L/R so 3BSM bearing rotations and Turbojet.vectoringTransforms cannot twist thrust.
        nozTfL.SetParent(engPartL.transform, true);
        nozTfR.SetParent(engPartR.transform, true);
        nozTfL.rotation = root.rotation;
        nozTfR.rotation = root.rotation;
        Vector3 cruiseLocalL = nozTfL.localPosition;
        Vector3 cruiseLocalR = nozTfR.localPosition;
        Vector3 hoverOffset = Vector3.forward * (0.40f * Kr37Domain.AirframeScale);
        Vector3 hoverLocalL = cruiseLocalL + hoverOffset;
        Vector3 hoverLocalR = cruiseLocalR + hoverOffset;

        // Reuse donor port jet on Engine_L, stripping unrelated donor children before cloning Engine_R.
        for (int i = 1; i < donorJets.Length; i++)
            if (donorJets[i] != null) Object.DestroyImmediate(donorJets[i].gameObject);

        foreach (AeroPart strayAero in protoJet.GetComponentsInChildren<AeroPart>(true))
            if (strayAero != null) Object.DestroyImmediate(strayAero);
        foreach (Collider strayCol in protoJet.GetComponentsInChildren<Collider>(true))
            if (strayCol != null) Object.DestroyImmediate(strayCol);

        for (int c = protoJet.transform.childCount - 1; c >= 0; c--)
        {
            Transform child = protoJet.transform.GetChild(c);
            // 0.35 moved the nozzle roar to the aircraft, so a nozzle child may carry no AudioSource any more.
            if (child != null && child.GetComponentInChildren<AudioSource>(true) == null && child.GetComponentInChildren<JetNozzle>(true) == null)
                Object.DestroyImmediate(child.gameObject);
        }

        protoJet.transform.SetParent(engPartL.transform, false);
        protoJet.transform.localPosition = Vector3.zero;
        protoJet.transform.rotation = root.rotation;
        protoJet.name = "Turbojet_L";

        Turbojet jetR = Object.Instantiate(protoJet, engPartR.transform, false);
        jetR.name = "Turbojet_R";
        jetR.transform.localPosition = Vector3.zero;
        jetR.transform.rotation = root.rotation;

        JetNozzle nozL = BindNozzle(protoJet, engPartL, nozTfL, FindNodeOrNull(nodes, "BS_KR37_Afterburner_L"), protoNozzle, out Transform fitL, out Renderer flameL, out Renderer linerL);
        JetNozzle nozR = BindNozzle(jetR, engPartR, nozTfR, FindNodeOrNull(nodes, "BS_KR37_Afterburner_R"), protoNozzle, out Transform fitR, out Renderer flameR, out Renderer linerR);
        // The game's flight roar (Aircraft.UpdateAudio) averages these nozzles; point it at the refit pair, not the donor's.
        aircraft.nozzles = new[] { nozL, nozR };

        ConfigureTurbojet(protoJet, aircraft, engPartL, ResolveAeroPart(nodes, "BS_KR37_Nacelle_L", aircraft), nozL, nozTfL);
        ConfigureTurbojet(jetR, aircraft, engPartR, ResolveAeroPart(nodes, "BS_KR37_Nacelle_R", aircraft), nozR, nozTfR);

        // Keep SwivelDuctSystem on aircraft root GameObject so it remains parented with Kr37Propulsion after SetComplexPhysics().
        SwivelDuctSystem swivel = aircraft.GetComponent<SwivelDuctSystem>();
        if (swivel == null)
        {
            foreach (SwivelDuctSystem old in aircraft.GetComponentsInChildren<SwivelDuctSystem>(true))
                if (old != null && old.gameObject != aircraft.gameObject) Object.DestroyImmediate(old);
            swivel = aircraft.gameObject.AddComponent<SwivelDuctSystem>();
        }

        if (GameRefs.AircraftRefs.SwivelAircraftRef != null)
            GameRefs.AircraftRefs.SwivelAircraftRef(swivel) = aircraft;
        if (GameRefs.AircraftRefs.SwivelMaxAirspeedRef != null)
            GameRefs.AircraftRefs.SwivelMaxAirspeedRef(swivel) = MaxSwivelAirspeed;
        if (GameRefs.AircraftRefs.SwivelSpeedRef != null)
            GameRefs.AircraftRefs.SwivelSpeedRef(swivel) = SwivelRate;
        if (GameRefs.AircraftRefs.SwivelThrustDoorSpeedRef != null)
            GameRefs.AircraftRefs.SwivelThrustDoorSpeedRef(swivel) = LiftDoorRate;
        if (GameRefs.AircraftRefs.SwivelShortLandingSpeedRef != null)
            GameRefs.AircraftRefs.SwivelShortLandingSpeedRef(swivel) = 52f;
        if (GameRefs.AircraftRefs.SwivelShortTakeoffSpeedRef != null)
            GameRefs.AircraftRefs.SwivelShortTakeoffSpeedRef(swivel) = 62f;

        Transform[] seg1 = { FindNodeOrNull(nodes, "BS_KR37_NozzleSeg1_L"), FindNodeOrNull(nodes, "BS_KR37_NozzleSeg1_R") };
        Transform[] seg2 = { FindNodeOrNull(nodes, "BS_KR37_NozzleSeg2_L"), FindNodeOrNull(nodes, "BS_KR37_NozzleSeg2_R") };
        Transform[] seg3 = { FindNodeOrNull(nodes, "BS_KR37_NozzleSeg3_L"), FindNodeOrNull(nodes, "BS_KR37_NozzleSeg3_R") };
        Transform[] rotors =
        {
            FindNodeOrNull(nodes, "BS_KR37_LiftFan_1"), FindNodeOrNull(nodes, "BS_KR37_LiftFan_2"),
            FindNodeOrNull(nodes, "BS_KR37_LiftFan_3"), FindNodeOrNull(nodes, "BS_KR37_LiftFan_4"),
        };
        Transform[] fanThrusts =
        {
            FindNodeOrNull(nodes, "LiftJet_Thrust_1"), FindNodeOrNull(nodes, "LiftJet_Thrust_2"),
            FindNodeOrNull(nodes, "LiftJet_Thrust_3"), FindNodeOrNull(nodes, "LiftJet_Thrust_4"),
        };
        Transform[] louvres =
        {
            FindNodeOrNull(nodes, "BS_KR37_LiftLouvre_1"), FindNodeOrNull(nodes, "BS_KR37_LiftLouvre_2"),
            FindNodeOrNull(nodes, "BS_KR37_LiftLouvre_3"), FindNodeOrNull(nodes, "BS_KR37_LiftLouvre_4"),
            FindNodeOrNull(nodes, "BS_KR37_LiftLouvre_5"), FindNodeOrNull(nodes, "BS_KR37_LiftLouvre_6"),
        };
        Transform[] doors = { FindNodeOrNull(nodes, "BS_KR37_LiftDoor_L"), FindNodeOrNull(nodes, "BS_KR37_LiftDoor_R") };
        Transform[] vanes =
        {
            FindNodeOrNull(nodes, "BS_KR37_LiftVane_1"), FindNodeOrNull(nodes, "BS_KR37_LiftVane_2"),
            FindNodeOrNull(nodes, "BS_KR37_LiftVane_3"), FindNodeOrNull(nodes, "BS_KR37_LiftVane_4"),
        };
        Transform[] rcs =
        {
            FindNodeOrNull(nodes, "RCS_Nose"),
            FindNodeOrNull(nodes, "RCS_Wing_L"),
            FindNodeOrNull(nodes, "RCS_Wing_R"),
            FindNodeOrNull(nodes, "RCS_Boom_L"),
            FindNodeOrNull(nodes, "RCS_Boom_R"),
        };

        // LiftFan force vector points UP (+Y, slight forward reaction to 5 deg aft exhaust cant).
        Quaternion liftThrustRot = root.rotation * Quaternion.LookRotation((Vector3.up + Vector3.forward * 0.0875f).normalized, -Vector3.forward);
        for (int i = 0; i < fanThrusts.Length; i++)
            if (fanThrusts[i] != null) fanThrusts[i].rotation = liftThrustRot;

        // Orient RCS puffers so .forward matches each channel's positive reaction axis.
        if (rcs[0] != null) rcs[0].rotation = root.rotation * Quaternion.LookRotation(Vector3.up, -Vector3.forward);
        if (rcs[1] != null) rcs[1].rotation = root.rotation * Quaternion.LookRotation(Vector3.up, -Vector3.forward);
        if (rcs[2] != null) rcs[2].rotation = root.rotation * Quaternion.LookRotation(Vector3.up, -Vector3.forward);
        if (rcs[3] != null) rcs[3].rotation = root.rotation * Quaternion.LookRotation(Vector3.left, Vector3.up);
        if (rcs[4] != null) rcs[4].rotation = root.rotation * Quaternion.LookRotation(Vector3.right, Vector3.up);

        PopulateSwivelArrays(swivel, seg1, seg2, seg3, liftBayPart, fanThrusts, nozTfL, nozTfR, rotors, protoJet, jetR, louvres, doors, vanes, rcs, aircraft);

        Kr37Propulsion prop = aircraft.gameObject.AddComponent<Kr37Propulsion>();
        prop.aircraft = aircraft;
        prop.engines = new[] { protoJet, jetR };
        prop.nozzles = new[] { nozL, nozR };
        prop.seg1Bearings = seg1;
        prop.seg2Bearings = seg2;
        prop.seg3Bearings = seg3;
        prop.nozzleThrustTransforms = new[] { nozTfL, nozTfR };
        prop.nozzleCruiseLocalPos = new[] { cruiseLocalL, cruiseLocalR };
        prop.nozzleHoverLocalPos = new[] { hoverLocalL, hoverLocalR };
        prop.afterburnerFits = new[] { fitL, fitR };
        prop.afterburnerFlames = new[] { flameL, flameR };
        prop.afterburnerLiners = new[] { linerL, linerR };
        prop.liftFanRotors = rotors;
        prop.liftFanThrusts = fanThrusts;
        prop.liftLouvres = louvres;
        prop.liftDoors = doors;
        prop.liftVanes = vanes;
        prop.rcsThrusters = rcs;
        prop.liftBay = liftBayPart;
        prop.rcsOwners = Array.ConvertAll(rcs, t => t != null ? t.GetComponentInParent<AeroPart>(true) : null);
        prop.wingOutL = FindNodeOrNull(nodes, "BS_KR37_Wing_Out_L");
        prop.wingOutR = FindNodeOrNull(nodes, "BS_KR37_Wing_Out_R");
        AeroPart ailL = ResolveAeroPart(nodes, "BS_KR37_Aileron_L", aircraft);
        AeroPart ailR = ResolveAeroPart(nodes, "BS_KR37_Aileron_R", aircraft);
        prop.aileronL = ailL != null ? ailL.GetComponent<ControlSurface>() : null;
        prop.aileronR = ailR != null ? ailR.GetComponent<ControlSurface>() : null;
        Transform tipL = FindNodeOrNull(nodes, "BS_KR37_WingtipRod_L");
        Transform tipR = FindNodeOrNull(nodes, "BS_KR37_WingtipRod_R");
        prop.foldPivotsL = FoldPivots(prop.wingOutL, prop.aileronL, tipL);
        prop.foldPivotsR = FoldPivots(prop.wingOutR, prop.aileronR, tipR);
        prop.foldSignL = ComputeUpwardFoldSign(prop.wingOutL, tipL, root, fallbackSign: 1f);
        prop.foldSignR = ComputeUpwardFoldSign(prop.wingOutR, tipR, root, fallbackSign: -1f);

        if (parameters != null)
        {
            parameters.verticalLanding = true;
            parameters.shortLandingSpeed = 52f;
        }
    }

    private static Transform[] FoldPivots(Transform wing, ControlSurface aileron, Transform tip)
    {
        if (wing == null) return Array.Empty<Transform>();
        Transform hinge = aileron != null && aileron.visibleMesh != null ? aileron.visibleMesh.transform : null;
        return new[] { wing, hinge != null ? hinge.parent : null, tip != null ? tip.parent : null };
    }

    private static float ComputeUpwardFoldSign(Transform wingOut, Transform wingtip, Transform root, float fallbackSign)
    {
        if (wingOut == null || wingtip == null || root == null) return fallbackSign;
        Vector3 localTip = wingOut.InverseTransformPoint(wingtip.position);
        Vector3 posTip = Quaternion.Euler(0f, 0f, 95f) * localTip;
        Vector3 negTip = Quaternion.Euler(0f, 0f, -95f) * localTip;
        Vector3 worldPos = wingOut.parent != null
            ? wingOut.parent.TransformPoint(wingOut.localPosition + wingOut.localRotation * posTip)
            : wingOut.TransformPoint(posTip);
        Vector3 worldNeg = wingOut.parent != null
            ? wingOut.parent.TransformPoint(wingOut.localPosition + wingOut.localRotation * negTip)
            : wingOut.TransformPoint(negTip);
        return root.InverseTransformPoint(worldPos).y >= root.InverseTransformPoint(worldNeg).y ? 1f : -1f;
    }

    private static JetNozzle BindNozzle(Turbojet jet, AeroPart part, Transform thrustTf, Transform afterburnerVis, JetNozzle template,
        out Transform fitTransform, out Renderer flameRenderer, out Renderer linerRenderer)
    {
        fitTransform = null;
        flameRenderer = null;
        linerRenderer = null;
        JetNozzle existing = jet.GetComponentInChildren<JetNozzle>(true);
        if (existing == null && template != null)
        {
            existing = Object.Instantiate(template, thrustTf, false);
            existing.name = "JetNozzle";
        }
        if (existing == null) return null;

        existing.transform.SetParent(thrustTf, false);
        existing.transform.localPosition = Vector3.zero;
        existing.transform.localRotation = Quaternion.identity;
        existing.part = part;
        existing.turbojet = jet;
        existing.engine = jet.gameObject;
        existing.thrustTransform = thrustTf;
        existing.thrustProportion = 1f;
        existing.vectorTransforms = Array.Empty<Transform>();
        if (existing.afterburners != null && existing.afterburners.Length > 0 && existing.afterburners[0] != null)
        {
            existing.afterburners[0].thrust = (Kr37Domain.RearJetReheatThrustKn - Kr37Domain.RearJetDryThrustKn) * 1000f;
            existing.afterburners[0].thrustDirection = thrustTf;
            fitTransform = FitFlame(existing.afterburners[0], afterburnerVis, out flameRenderer, out linerRenderer);
        }
        return existing;
    }

    // Outer exit diameters (m) of the KR-37 petals and of the stock afterburner nozzles (Revoker and Vortex alike), and how
    // far the stock glowing liner shrinks to sit inside the petals (just under the gas / outer exit diameter ratio).
    private const float NozzleExitM = 0.86f;
    private const float StockNozzleExitM = 1.04f;
    private const float LinerInset = 0.85f;
    private const string RoundFlameDonor = "Fighter1"; // FS-12 Revoker
    // Twice the Revoker's: at its brightness the twin plumes read as brown tubes against bright sky. The donor's heat haze
    // stays hidden (InstallModel), because it draws over the flame and smears the airframe into the sky.
    private const float FlameBrightness = 160f;

    // The game's afterburner flame and glowing nozzle liner (both driven by JetNozzle) hang on the visual nozzle exit: the
    // marker is the art plume cone on Seg3, which swivels with the nozzle. The cone itself read as solid orange blobs, so it
    // is only a marker now. The Vortex donor's flame is short and flattened; the FS-12 Revoker's flame and liner are round
    // like the KR-37's petals, so they are borrowed (meshes, materials, brightness and layout), scaled to the KR-37 exit.
    // JetNozzle rewrites the flame's own scale every frame, so the fit lives on a parent, starting at the Bearing 3 plane
    // just inside the petals.
    private static Transform FitFlame(JetNozzle.Afterburner stage, Transform marker,
        out Renderer flameOut, out Renderer linerOut)
    {
        flameOut = null;
        linerOut = null;
        Renderer flame = stage.flameRenderer;
        if (flame == null || marker == null || !flame.TryGetComponent(out MeshFilter flameMesh) ||
            !marker.TryGetComponent(out MeshFilter coneMesh) || coneMesh.sharedMesh == null) return null;
        float downstream = Mathf.Sign(coneMesh.sharedMesh.bounds.center.z); // the art cone runs from the exit along local z
        // forceRenderingOff does not survive the spawn copy; an empty filter does (as MegaplaneArt.HideDonor).
        if (marker.TryGetComponent(out Renderer cone)) cone.enabled = false;
        coneMesh.sharedMesh = null;

        JetNozzle round = Encyclopedia.Lookup.TryGetValue(RoundFlameDonor, out UnitDefinition revoker) && revoker.unitPrefab != null
            ? revoker.unitPrefab.GetComponentInChildren<JetNozzle>(true) : null;
        JetNozzle.Afterburner source = round != null && round.afterburners != null && round.afterburners.Length > 0 ? round.afterburners[0] : null;
        Renderer stockFlame = source != null ? source.flameRenderer : null;
        if (stockFlame != null && stockFlame.TryGetComponent(out MeshFilter roundMesh) && roundMesh.sharedMesh != null)
        {
            flameMesh.sharedMesh = roundMesh.sharedMesh;
            flame.sharedMaterial = stockFlame.sharedMaterial;
            stage.flameBrightness = FlameBrightness;
        }
        if (flameMesh.sharedMesh == null) return null;

        Bounds b = flameMesh.sharedMesh.bounds; // the flame burns toward its local -z
        float s = NozzleExitM / StockNozzleExitM;
        Transform fit = new GameObject("KR37 afterburner flame").transform;
        fit.SetParent(marker, false);
        fit.localRotation = downstream < 0f ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
        fit.localScale = new Vector3(s, s, s);
        flame.transform.SetParent(fit, false);
        flame.transform.localRotation = Quaternion.identity;
        flame.transform.localPosition = new Vector3(-b.center.x, -b.center.y, -b.max.z);
        flame.enabled = false;
        // Hand JetNozzle.Afterburner a silent mesh-less proxy so vanilla Run() keeps computing afterburnerAmount,
        // thrust, fuel, IR and audio without fighting AircraftThrustFx over the visible flame renderer.
        if (flame.sharedMaterial != null)
            stage.flameRenderer = CreateSilentStageProxy(fit, "KR37_AfterburnerStageProxy", flame.sharedMaterial);
        flameOut = flame;

        // The liner keeps the Revoker's place relative to its flame; InstallModel hid it with the rest of the donor.
        Renderer liner = stage.nozzleGlowRenderer, stockLiner = source != null ? source.nozzleGlowRenderer : null;
        if (liner == null || stockFlame == null || stockLiner == null || !liner.TryGetComponent(out MeshFilter linerMesh) ||
            !stockLiner.TryGetComponent(out MeshFilter roundLiner) || roundLiner.sharedMesh == null) return fit;
        Transform from = stockFlame.transform, to = stockLiner.transform;
        linerMesh.sharedMesh = roundLiner.sharedMesh;
        liner.sharedMaterial = stockLiner.sharedMaterial;
        stage.nozzleGlowBrightness = source.nozzleGlowBrightness;
        liner.transform.SetParent(fit, false);
        liner.transform.localPosition = flame.transform.localPosition + from.InverseTransformPoint(to.position);
        liner.transform.localRotation = Quaternion.Inverse(from.rotation) * to.rotation;
        Vector3 own = to.lossyScale, frame = from.lossyScale;
        liner.transform.localScale = new Vector3(own.x / frame.x * LinerInset, own.y / frame.y * LinerInset, own.z / frame.z);
        liner.enabled = true;
        if (liner.sharedMaterial != null)
            stage.nozzleGlowRenderer = CreateSilentStageProxy(fit, "KR37_NozzleGlowStageProxy", liner.sharedMaterial);
        linerOut = liner;
        return fit;
    }

    private static Renderer CreateSilentStageProxy(Transform parent, string name, Material sharedMaterial)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        MeshRenderer proxy = go.AddComponent<MeshRenderer>();
        proxy.sharedMaterial = sharedMaterial;
        proxy.forceRenderingOff = true;
        proxy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        proxy.receiveShadows = false;
        proxy.enabled = false;
        return proxy;
    }

    private static void ConfigureTurbojet(Turbojet jet, Aircraft aircraft, AeroPart part, AeroPart intake, JetNozzle nozzle, Transform thrustTf)
    {
        jet.maxThrust = Kr37Domain.RearJetDryThrustKn * 1000f;
        if (GameRefs.AircraftRefs.TurbojetAircraftRef != null)
            GameRefs.AircraftRefs.TurbojetAircraftRef(jet) = aircraft;
        if (GameRefs.AircraftRefs.TurbojetNozzlesRef != null)
            GameRefs.AircraftRefs.TurbojetNozzlesRef(jet) = nozzle != null ? new[] { nozzle } : Array.Empty<JetNozzle>();
        if (GameRefs.AircraftRefs.TurbojetVectoringTransformsRef != null)
            GameRefs.AircraftRefs.TurbojetVectoringTransformsRef(jet) = Array.Empty<Transform>();
        // Like the FS-20's intake: a wrecked or lost nacelle starves its engine. The engine stays first (Turbojet.Awake reads [0]).
        GameRefs.AircraftRefs.TurbojetCriticalParts?.SetValue(jet,
            intake != null && intake != part ? new UnitPart[] { part, intake } : new UnitPart[] { part });
        if (GameRefs.AircraftRefs.TurbojetControlInputsRef != null)
            GameRefs.AircraftRefs.TurbojetControlInputsRef(jet) = aircraft.GetInputs();
        float maxRpm = Mathf.Max(1f, jet.GetMaxRPM());
        jet.startupRate = Mathf.Max(jet.startupRate, maxRpm * 0.25f);
        jet.spoolRate = Mathf.Max(jet.spoolRate, maxRpm * 0.8f);
    }

    private static void PopulateSwivelArrays(
        SwivelDuctSystem swivel,
        Transform[] seg1, Transform[] seg2, Transform[] seg3,
        AeroPart liftBayPart, Transform[] fanThrusts, Transform nozTfL, Transform nozTfR,
        Transform[] rotors, Turbojet jetL, Turbojet jetR,
        Transform[] louvres, Transform[] doors, Transform[] vanes, Transform[] rcs, Aircraft aircraft)
    {
        // 6 Bearings (NozzleSeg1/2/3_L/R)
        if (GameRefs.AircraftRefs.SwivelBearingType != null && GameRefs.AircraftRefs.SwivelBearings != null)
        {
            var bearings = Array.CreateInstance(GameRefs.AircraftRefs.SwivelBearingType, 6);
            Transform[] tfs = { seg1[0], seg1[1], seg2[0], seg2[1], seg3[0], seg3[1] };
            for (int i = 0; i < 6; i++)
            {
                object b = Activator.CreateInstance(GameRefs.AircraftRefs.SwivelBearingType);
                GameRefs.AircraftRefs.BearingTransform?.SetValue(b, tfs[i]);
                GameRefs.AircraftRefs.BearingMinAngles?.SetValue(b, Vector3.zero);
                GameRefs.AircraftRefs.BearingMaxAngles?.SetValue(b, new Vector3(0f, 0f, 90f));
                GameRefs.AircraftRefs.BearingYawFactor?.SetValue(b, i >= 4 ? new Vector3(0f, 0f, 6f) : Vector3.zero);
                GameRefs.AircraftRefs.BearingUseCurve?.SetValue(b, false);
                bearings.SetValue(b, i);
            }
            GameRefs.AircraftRefs.SwivelBearings.SetValue(swivel, bearings);
        }

        // 4 LiftFans
        if (GameRefs.AircraftRefs.SwivelLiftFanType != null && GameRefs.AircraftRefs.SwivelLiftFans != null)
        {
            var fans = Array.CreateInstance(GameRefs.AircraftRefs.SwivelLiftFanType, 4);
            for (int i = 0; i < 4; i++)
            {
                object f = Activator.CreateInstance(GameRefs.AircraftRefs.SwivelLiftFanType);
                GameRefs.AircraftRefs.LiftFanPart?.SetValue(f, liftBayPart);
                GameRefs.AircraftRefs.LiftFanThrustTransform?.SetValue(f, fanThrusts[i]);
                GameRefs.AircraftRefs.LiftFanNozzleThrustTransform?.SetValue(f, (i % 2 == 0) ? nozTfL : nozTfR);
                GameRefs.AircraftRefs.LiftFanBladeTransform?.SetValue(f, rotors[i]);
                GameRefs.AircraftRefs.LiftFanJet?.SetValue(f, (i % 2 == 0) ? jetL : jetR);
                GameRefs.AircraftRefs.LiftFanThrustProportion?.SetValue(f, 0.25f);
                GameRefs.AircraftRefs.LiftFanPitchFactor?.SetValue(f, 6500f);
                GameRefs.AircraftRefs.LiftFanParasiticLoss?.SetValue(f, ParasiticDuctLossN);
                GameRefs.AircraftRefs.LiftFanRotateSpeed?.SetValue(f, FanMaxRpmSpeed);
                fans.SetValue(f, i);
            }
            GameRefs.AircraftRefs.SwivelLiftFans.SetValue(swivel, fans);
        }

        // 6 MovingPanels (LiftLouvre_1..6)
        if (GameRefs.AircraftRefs.SwivelMovingPanelType != null && GameRefs.AircraftRefs.SwivelMovingPanels != null)
        {
            var panels = Array.CreateInstance(GameRefs.AircraftRefs.SwivelMovingPanelType, louvres.Length);
            for (int i = 0; i < louvres.Length; i++)
            {
                object p = Activator.CreateInstance(GameRefs.AircraftRefs.SwivelMovingPanelType);
                GameRefs.AircraftRefs.MovingPanelTransform?.SetValue(p, louvres[i]);
                GameRefs.AircraftRefs.MovingPanelMinRotation?.SetValue(p, Vector3.zero);
                GameRefs.AircraftRefs.MovingPanelMaxRotation?.SetValue(p, new Vector3(-LouvresOpenDeg, 0f, 0f));
                GameRefs.AircraftRefs.MovingPanelExtraDrag?.SetValue(p, 0.04f);
                GameRefs.AircraftRefs.MovingPanelUnitPart?.SetValue(p, liftBayPart);
                panels.SetValue(p, i);
            }
            GameRefs.AircraftRefs.SwivelMovingPanels.SetValue(swivel, panels);
        }

        // 6 ThrustDoors (LiftDoor_L/R + LiftVane_1..4)
        if (GameRefs.AircraftRefs.SwivelThrustDoorType != null && GameRefs.AircraftRefs.SwivelThrustDoors != null)
        {
            var list = Array.CreateInstance(GameRefs.AircraftRefs.SwivelThrustDoorType, 6);
            Transform[] doorTfs = { doors[0], doors[1], vanes[0], vanes[1], vanes[2], vanes[3] };
            Vector3[] maxAngles =
            {
                new Vector3(0f, 0f, -LiftDoorsOpenDeg),
                new Vector3(0f, 0f, LiftDoorsOpenDeg),
                new Vector3(LiftVanesDeflectDeg, 0f, 0f),
                new Vector3(LiftVanesDeflectDeg, 0f, 0f),
                new Vector3(LiftVanesDeflectDeg, 0f, 0f),
                new Vector3(LiftVanesDeflectDeg, 0f, 0f),
            };
            for (int i = 0; i < 6; i++)
            {
                object d = Activator.CreateInstance(GameRefs.AircraftRefs.SwivelThrustDoorType);
                GameRefs.AircraftRefs.ThrustDoorTransform?.SetValue(d, doorTfs[i]);
                GameRefs.AircraftRefs.ThrustDoorMinAngle?.SetValue(d, Vector3.zero);
                GameRefs.AircraftRefs.ThrustDoorMaxAngle?.SetValue(d, maxAngles[i]);
                list.SetValue(d, i);
            }
            GameRefs.AircraftRefs.SwivelThrustDoors.SetValue(swivel, list);
        }

        // 5 RCS Thrusters
        if (GameRefs.AircraftRefs.SwivelThrusterType != null && GameRefs.AircraftRefs.SwivelThrusters != null)
        {
            var thrusters = Array.CreateInstance(GameRefs.AircraftRefs.SwivelThrusterType, rcs.Length);
            UnitPart rootPart = aircraft.GetComponent<UnitPart>();
            for (int i = 0; i < rcs.Length; i++)
            {
                object t = Activator.CreateInstance(GameRefs.AircraftRefs.SwivelThrusterType);
                GameRefs.AircraftRefs.ThrusterJet?.SetValue(t, i % 2 == 0 ? jetL : jetR);
                GameRefs.AircraftRefs.ThrusterPart?.SetValue(t, rootPart);
                GameRefs.AircraftRefs.ThrusterThrustTransform?.SetValue(t, rcs[i]);
                GameRefs.AircraftRefs.ThrusterMaxThrust?.SetValue(t, 11000f);
                GameRefs.AircraftRefs.ThrusterRollFactor?.SetValue(t, i == 1 ? -1f : i == 2 ? 1f : 0f);
                GameRefs.AircraftRefs.ThrusterMinSwivel?.SetValue(t, 0.25f);
                GameRefs.AircraftRefs.ThrusterMinAlt?.SetValue(t, 0f);
                GameRefs.AircraftRefs.ThrusterMaxSpeed?.SetValue(t, 139f);
                thrusters.SetValue(t, i);
            }
            GameRefs.AircraftRefs.SwivelThrusters.SetValue(swivel, thrusters);
        }
    }

    private static AeroPart ResolveAeroPart(Dictionary<string, Transform> nodes, string name, Aircraft aircraft)
    {
        if (nodes != null && nodes.TryGetValue(name, out Transform t) && t != null)
        {
            AeroPart part = t.GetComponentInParent<AeroPart>(true);
            if (part != null) return part;
        }
        return aircraft.GetComponent<AeroPart>();
    }

    private static Transform FindNode(Dictionary<string, Transform> nodes, string key, Transform fallbackParent)
    {
        if (nodes != null && nodes.TryGetValue(key, out Transform t) && t != null) return t;
        var go = new GameObject(key);
        go.transform.SetParent(fallbackParent, false);
        if (nodes != null) nodes[key] = go.transform;
        return go.transform;
    }

    private static Transform FindNodeOrNull(Dictionary<string, Transform> nodes, string key) =>
        nodes != null && nodes.TryGetValue(key, out Transform t) ? t : null;
}
