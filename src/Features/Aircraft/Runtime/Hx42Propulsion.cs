using BoscaliSummer.Core.Math;
using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Twin WS-24C compact 3-stream adaptive turbofans, ±28°/±20° serrated 2D/3D TVC nozzles,
/// 5-louver active strake vortex boost, leading-edge flaps, canted twin-fin rudder toe-in airbrakes,
/// folding ventral fin, parked COFFIN hatch, and 95° post-stall Herbst + full-regime CRANE-AFC FBW controller for HX-42 «Lingfeng».
/// </summary>
internal sealed class Hx42Propulsion : MonoBehaviour
{
    private const float VentralFinRate = 2.8f;
    private const float VaneRate = 5.8f;
    private const float LeFlapRate = 4.8f;
    private const float RudderToeRate = 6.0f;
    private const float TvcSmoothRate = 285f;
    private const float FlameBrightness = 195f;
    private const float FlatNozzleWidthM = 1.05f;
    private const float FlatNozzleHeightM = 0.56f;
    private const float StockNozzleExitM = 1.04f;

    internal static readonly Dictionary<Turbojet, Hx42Propulsion> Jets = new Dictionary<Turbojet, Hx42Propulsion>();
    internal static readonly List<Hx42Propulsion> Active = new List<Hx42Propulsion>();

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Turbojet[] engines;
    [SerializeField] private JetNozzle[] nozzles;
    [SerializeField] private Transform[] thrustTransforms;
    [SerializeField] private Transform[] afterburnerFits;
    [SerializeField] private Renderer[] afterburnerFlames;
    [SerializeField] private Renderer[] afterburnerLiners;
    [SerializeField] private Transform[] paddleUp;
    [SerializeField] private Transform[] paddleLo;
    [SerializeField] private Transform[] yawCheeks;
    [SerializeField] private Transform[] vortexVanesL;
    [SerializeField] private Transform[] vortexVanesR;
    [SerializeField] private Transform leFlapL;
    [SerializeField] private Transform leFlapR;
    [SerializeField] private Transform rudderL;
    [SerializeField] private Transform rudderR;
    [SerializeField] private Transform ventralFin;
    [SerializeField] private Transform canopyHatch;
    [SerializeField] private Transform canopyLeft;
    [SerializeField] private Transform canopyRight;
    [SerializeField] private Transform canopyBrow;
    [SerializeField] private Transform coffinLidHinge;
    [SerializeField] private Renderer plasmaAfcRendererL;
    [SerializeField] private Renderer plasmaAfcRendererR;
    [SerializeField] private LandingGear[] landingGears;
    [SerializeField] private float[] baseFuelMin;
    [SerializeField] private float[] baseFuelMax;
    [SerializeField] private float[] baseIrMin;
    [SerializeField] private float[] baseIrMax;

    private Hx42Systems systems;
    private Hx42WeaponState weaponState;
    private Quaternion[] vortexVanesRestL;
    private Quaternion[] vortexVanesRestR;
    private Quaternion leFlapRestL = Quaternion.identity;
    private Quaternion leFlapRestR = Quaternion.identity;
    private Quaternion rudderRestL = Quaternion.identity;
    private Quaternion rudderRestR = Quaternion.identity;
    private Quaternion[] paddleUpRest = { Quaternion.identity, Quaternion.identity };
    private Quaternion[] paddleLoRest = { Quaternion.identity, Quaternion.identity };
    private Quaternion[] yawCheeksRest = { Quaternion.identity, Quaternion.identity };
    private Quaternion ventralFinRest = Quaternion.identity;
    private Quaternion canopyRest = Quaternion.identity;
    private Quaternion canopyLeftRest = Quaternion.identity;
    private Quaternion canopyRightRest = Quaternion.identity;
    private Quaternion canopyBrowRest = Quaternion.identity;
    private Vector3 canopyBrowRestPos;
    private Quaternion coffinLidRest = Quaternion.identity;
    private Vector3 coffinLidAxis = Vector3.right;
    private int canopyOverrideMode = -1; // -1 = auto parked off, 0 = force closed, 1 = force open (parked only)
    private MaterialPropertyBlock plasmaBlock;
    private int plasmaSlotL = -1;
    private int plasmaSlotR = -1;
    private float plasmaAfc01 = 0.08f;
    private float[] tvcPitchDeg = new float[2];
    private float[] tvcYawDeg = new float[2];
    private float capturedPitchCmd;
    private float capturedYawCmd;
    private float capturedRollCmd;
    private bool hasCapturedCmd;
    private float vortexLiftN;
    private float vaneOpen01;
    private float leFlapDeg;
    private float rudderToeDeg;
    private float ventralFinDeployed01;
    private float canopyOpen01;
    private Hx42Hatch hatch;
    private bool hatchSeeded;
    private float currentMach;
    private float currentAoaDeg;
    private bool simHerbstOverride;
    private bool netHerbstOverride;
    private bool localHerbstRequested;
    private bool herbstActive;
    private bool lastPublishedHerbst;
    private UnitPart ventralFinPart;
    private UnitPart strakePartL;
    private UnitPart strakePartR;
    private UnitPart leFlapPartL;
    private UnitPart leFlapPartR;
    private UnitPart rudderPartL;
    private UnitPart rudderPartR;
    private UnitPart canopyPart;
    private readonly UnitPart[] engineParts = new UnitPart[2];
    private readonly float[] visualAbAmount = new float[2];
    private AircraftThrustFx thrustFx;
    private Hx42AdaptivePropulsionState streamState = new Hx42AdaptivePropulsionState(Hx42StreamMode.EcoThreeStream, false, 0.72f, 0.58f, "3-STRM ECO");
    private bool fbwBaseCaptured;
    private float baseFbwAlphaLimiter = Hx42Domain.CarefreeAoaLimitDeg;
    private float baseFbwAlphaStrength = 0.07f;
    private float baseFbwGLimit = Hx42Domain.AircraftGLimit;
    private float baseFbwMaxPitchVel = 3.65f;

    internal struct FbwRestoreState
    {
        public bool Active;
        public bool HerbstDirect;
        public float AlphaLimiter;
        public float AlphaStrength;
        public float GLimit;
        public float MaxPitchVel;
        public float DirectPitch;
        public float DirectYaw;
        public float DirectRoll;
    }

    internal Aircraft Owner => aircraft;
    public bool AfterburnerActive => streamState.AfterburnerActive;
    public Hx42AdaptivePropulsionState StreamState => streamState;
    public bool VanesOpen => vaneOpen01 > 0.08f;
    public float VaneOpen01 => vaneOpen01;
    /// <summary>One engine's condition 0..1 for the cockpit screens: 0 is shot away or shut down.</summary>
    public float EngineHealth01(int i)
    {
        if (engines == null || i < 0 || i >= engines.Length || engines[i] == null
            || !engines[i].isActiveAndEnabled || PartDetached(engineParts[i])) return 0f;
        return engineParts[i] != null ? Mathf.Clamp01(engineParts[i].hitPoints / 100f) : 1f;
    }
    public float TvcPitchDeg => 0.5f * (tvcPitchDeg[0] + tvcPitchDeg[1]);
    public float TvcYawDeg => 0.5f * (tvcYawDeg[0] + tvcYawDeg[1]);
    public float AoADeg => currentAoaDeg;
    public float Mach => currentMach;
    public float CanopyOpen01 => canopyOpen01;
    /// <summary>The capsule's own lid under the petals, 0 sealed .. 1 swung up.</summary>
    public float CoffinLid01 => hatch.Inner;
    /// <summary>Breathing fluid in the capsule, 0 drained .. 1 full.</summary>
    public float CapsuleFill01 => hatch.Fluid;
    public float PlasmaAfc01 => plasmaAfc01;
    public bool HerbstActive => herbstActive;
    public bool HerbstOverrideRequested => IsLocalControlled() ? localHerbstRequested : netHerbstOverride;

    // Public methods matched by SimHooks / Hx42Automation.Command.
    public void SetPostStallOverride(bool enable)
    {
        simHerbstOverride = enable;
    }

    public void SetCanopyOpenOverride(int mode)
    {
        canopyOverrideMode = mode < 0 ? -1 : (mode > 0 ? 1 : 0);
    }

    public void SetBaysOpen(bool open)
    {
        if (weaponState == null) weaponState = GetComponent<Hx42WeaponState>();
        if (weaponState != null) weaponState.SetManualBaysOpen(open);
    }

    internal void ApplyAuthoritativeHerbst(bool enable)
    {
        if (IsLocalControlled()) localHerbstRequested = enable;
        else netHerbstOverride = enable;
    }

    internal void ApplyRemoteHerbst(bool enable)
    {
        if (!IsLocalControlled()) netHerbstOverride = enable;
    }

    private bool IsLocalControlled() => aircraft != null && aircraft.LocalSim && GameManager.IsLocalAircraft(aircraft);

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        systems = GetComponent<Hx42Systems>();
        weaponState = GetComponent<Hx42WeaponState>();

        if (leFlapL != null) leFlapRestL = leFlapL.localRotation;
        if (leFlapR != null) leFlapRestR = leFlapR.localRotation;
        if (rudderL != null)
        {
            rudderRestL = rudderL.localRotation;
            rudderPartL = rudderL.GetComponentInParent<UnitPart>(true);
        }
        if (rudderR != null)
        {
            rudderRestR = rudderR.localRotation;
            rudderPartR = rudderR.GetComponentInParent<UnitPart>(true);
        }
        if (ventralFin != null) ventralFinRest = ventralFin.localRotation;
        if (canopyHatch != null) canopyRest = canopyHatch.localRotation;
        if (canopyLeft != null) canopyLeftRest = canopyLeft.localRotation;
        if (canopyRight != null) canopyRightRest = canopyRight.localRotation;
        if (canopyBrow != null)
        {
            canopyBrowRest = canopyBrow.localRotation;
            canopyBrowRestPos = canopyBrow.localPosition;
        }
        if (coffinLidHinge != null)
        {
            coffinLidRest = coffinLidHinge.localRotation;
            if (coffinLidHinge.parent != null && aircraft != null)
                coffinLidAxis = coffinLidHinge.parent.InverseTransformDirection(aircraft.transform.right).normalized;
        }
        plasmaBlock = new MaterialPropertyBlock();
        if (plasmaAfcRendererL != null) plasmaSlotL = Hx42Materials.FindMaterialSlot(plasmaAfcRendererL, "HX42_Lights_Emit");
        if (plasmaAfcRendererR != null) plasmaSlotR = Hx42Materials.FindMaterialSlot(plasmaAfcRendererR, "HX42_Lights_Emit");
        vortexVanesRestL = CacheRestRotations(vortexVanesL);
        vortexVanesRestR = CacheRestRotations(vortexVanesR);
        CachePairRest(paddleUp, paddleUpRest);
        CachePairRest(paddleLo, paddleLoRest);
        CachePairRest(yawCheeks, yawCheeksRest);

        ventralFinPart = OwnerPart(ventralFin);
        strakePartL = vortexVanesL != null && vortexVanesL.Length > 0 ? OwnerPart(vortexVanesL[0]) : null;
        strakePartR = vortexVanesR != null && vortexVanesR.Length > 0 ? OwnerPart(vortexVanesR[0]) : null;
        leFlapPartL = OwnerPart(leFlapL);
        leFlapPartR = OwnerPart(leFlapR);
        canopyPart = OwnerPart(canopyHatch);
        for (int i = 0; i < 2; i++)
        {
            Transform engTf = engines != null && i < engines.Length && engines[i] != null ? engines[i].transform
                : (paddleUp != null && i < paddleUp.Length ? paddleUp[i] : null);
            engineParts[i] = OwnerPart(engTf);
        }
    }

    private static UnitPart OwnerPart(Transform t) => t != null ? t.GetComponentInParent<UnitPart>(true) : null;
    private static bool PartDetached(UnitPart p) => p != null && p.IsDetached();

    private static Quaternion[] CacheRestRotations(Transform[] nodes)
    {
        if (nodes == null || nodes.Length == 0) return Array.Empty<Quaternion>();
        var rots = new Quaternion[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
            rots[i] = nodes[i] != null ? nodes[i].localRotation : Quaternion.identity;
        return rots;
    }

    private static void CachePairRest(Transform[] nodes, Quaternion[] dest)
    {
        if (nodes == null || dest == null) return;
        for (int i = 0; i < nodes.Length && i < dest.Length; i++)
            dest[i] = nodes[i] != null ? nodes[i].localRotation : Quaternion.identity;
    }

    private void Start()
    {
        // Capture pristine FBW baselines once before any ControlsFilter.FlyByWire.Filter patch runs so
        // AoaFlyByWirePatch and Hx42FlyByWirePatch can never cross-pollute their saved restore values.
        if (aircraft != null)
        {
            ControlsFilter filter = aircraft.GetComponentInChildren<ControlsFilter>(true);
            if (filter != null && filter.flyByWire != null)
            {
                baseFbwAlphaLimiter = filter.flyByWire.alphaLimiter;
                baseFbwAlphaStrength = filter.flyByWire.alphaLimiterStrength;
                baseFbwGLimit = filter.flyByWire.gLimitPositive;
                baseFbwMaxPitchVel = filter.flyByWire.maxPitchAngularVel;
                fbwBaseCaptured = true;
            }
        }
        // Fold ventral fin flat immediately on spawn if landing gear is deployed so frame 0 has full runway clearance.
        bool gearDown = aircraft != null && aircraft.gearDeployed;
        ventralFinDeployed01 = gearDown ? 0f : 1f;
        ApplyVentralFinRotation();
        if (aircraft != null && !Application.isBatchMode && !GameManager.IsHeadless)
            InstallThrustFx();
    }

    private void InstallThrustFx()
    {
        var specs = new List<AircraftThrustEmitterSpec>(2);
        // Enable crisp shock-diamond core + inner ceramic liner glow (matching KR-37 proven standard); keep opaque
        // outer noise tube and wide distortion shimmer quad off so full-AB plumes look razor-clean & dry supercruise stays zero-plume!
        AircraftThrustProfile rearProfile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.StealthSupersonic)
            .WithScale(0.72f)
            .WithPlumeEnabled(core: true, outer: false, glow: true, shimmer: false)
            .WithTint(
                coreAb: new AircraftThrustColor(1.00f, 0.80f, 0.44f),
                plumeAb: new AircraftThrustColor(0.56f, 0.72f, 1.00f),
                glow: new AircraftThrustColor(0.95f, 0.50f, 0.16f))
            .WithLowIrFloor(0f);

        for (int i = 0; i < 2; i++)
        {
            Transform anchor = afterburnerFits != null && i < afterburnerFits.Length && afterburnerFits[i] != null
                ? afterburnerFits[i]
                : (thrustTransforms != null && i < thrustTransforms.Length ? thrustTransforms[i] : null);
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

        if (specs.Count > 0)
            thrustFx = AircraftThrustFx.Install(aircraft, specs.ToArray(), autoSampleThrottle: false);
    }

    private void OnEnable()
    {
        if (!Active.Contains(this)) Active.Add(this);
        if (engines != null)
        {
            for (int i = 0; i < engines.Length; i++)
                if (engines[i] != null) Jets[engines[i]] = this;
        }
    }

    private void OnDisable()
    {
        Active.Remove(this);
        if (engines != null)
        {
            for (int i = 0; i < engines.Length; i++)
                if (!ReferenceEquals(engines[i], null)) Jets.Remove(engines[i]);
        }
    }

    private void FixedUpdate()
    {
        if (aircraft == null || aircraft.disabled) return;
        if (systems == null) systems = GetComponent<Hx42Systems>();

        float altM = Mathf.Max(0f, aircraft.transform.position.y - Datum.LocalSeaY);
        float soundSpeed = Mathf.Max(295f, LevelInfo.GetSpeedOfSound(altM));
        currentMach = aircraft.speed / soundSpeed;

        if (aircraft.rb != null && aircraft.rb.linearVelocity.sqrMagnitude > 4f)
        {
            Vector3 localVel = aircraft.transform.InverseTransformDirection(aircraft.rb.linearVelocity);
            // Full signed ±180° AoA so the 95°..102° DARPA DBD-AFC Herbst soft-wall actually arrests pitch past 90°!
            currentAoaDeg = Mathf.Atan2(-localVel.y, localVel.z) * Mathf.Rad2Deg;
        }
        else
        {
            currentAoaDeg = 0f;
        }

        ControlInputs inputs = aircraft.GetInputs();
        float throttle = inputs != null ? inputs.throttle : 0f;
        streamState = Hx42Domain.EvaluateAdaptivePropulsion(throttle, currentMach, altM);

        // Enforce strake-damage VMO aeroelastic clamp smoothly if a strake is damaged/lost.
        if (aircraft.LocalSim && aircraft.rb != null && systems != null && systems.StrakeClamp.Clamped)
        {
            float vmo = systems.StrakeClamp.VmoMps;
            if (aircraft.speed > vmo)
            {
                float excess = aircraft.speed - vmo;
                Vector3 dragDir = -aircraft.rb.linearVelocity.normalized;
                aircraft.rb.AddForce(dragDir * (aircraft.rb.mass * Mathf.Min(28f, excess * 1.35f)), ForceMode.Force);
            }
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.deltaTime;
        bool airborne = aircraft.radarAlt > 2.2f && !aircraft.IsLanded();
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.Extending;

        // Publish the effective local Herbst mode (resolved each FBW tick) over Mirage if networked.
        bool localWantHerbst = airborne && herbstActive;
        if (IsLocalControlled())
        {
            localHerbstRequested = localWantHerbst;
            if (localWantHerbst != lastPublishedHerbst)
            {
                lastPublishedHerbst = localWantHerbst;
                Hx42Net.SendIntent(aircraft, Hx42Net.HerbstAction, localWantHerbst ? (byte)1 : (byte)0);
            }
        }

        // 1) Folding ventral fin (folds flat -90 deg to port when gear down or extending, snaps vertical in clean flight).
        float gearFold = ReadGearFoldAmount(gearDown);
        float targetFin = Hx42Domain.EvaluateVentralFinTarget(gearDown, gearFold);
        ventralFinDeployed01 = Mathf.MoveTowards(ventralFinDeployed01, targetFin, VentralFinRate * dt);
        ApplyVentralFinRotation();

        // 2) Active 5-louver strake vortex vanes (open up to 42 deg past 14 deg AoA or approach; flush stealth seal >= M1.0).
        float targetVane = Hx42Domain.EvaluateVortexVanesTarget(Mathf.Abs(currentAoaDeg), gearDown, currentMach, airborne);
        vaneOpen01 = Mathf.MoveTowards(vaneOpen01, targetVane, VaneRate * dt);
        ApplyVortexVanes();

        // 3) Leading-edge droop flaps (0..30 deg, preserving swept wing hinge rest rotation).
        float targetLe = Hx42Domain.EvaluateLeFlapDeg(Mathf.Abs(currentAoaDeg), currentMach, gearDown);
        leFlapDeg = Mathf.MoveTowards(leFlapDeg, targetLe, LeFlapRate * Hx42Domain.LeFlapMaxDeg * dt);
        Quaternion leOffset = Quaternion.Euler(leFlapDeg, 0f, 0f);
        if (leFlapL != null && !PartDetached(leFlapPartL)) leFlapL.localRotation = leFlapRestL * leOffset;
        if (leFlapR != null && !PartDetached(leFlapPartR)) leFlapR.localRotation = leFlapRestR * leOffset;

        // 3b) Symmetric canted twin-fin rudder toe-in airbrake visual (pre-multiplied in parent ControlSurface hinge frame).
        ControlInputs latInputs = aircraft.GetInputs();
        float targetToe = Hx42Domain.EvaluateCantedRudderToeInDeg(
            latInputs != null ? latInputs.throttle : 1f,
            latInputs != null ? latInputs.brake : 0f,
            airborne,
            aircraft.speed);
        rudderToeDeg = Mathf.MoveTowards(rudderToeDeg, targetToe, RudderToeRate * Hx42Domain.CantedRudderAirbrakeToeDeg * dt);
        if (rudderL != null && !PartDetached(rudderPartL)) rudderL.localRotation = Quaternion.Euler(rudderToeDeg, 0f, 0f) * rudderRestL;
        if (rudderR != null && !PartDetached(rudderPartR)) rudderR.localRotation = Quaternion.Euler(-rudderToeDeg, 0f, 0f) * rudderRestR;

        // 4) 3-Piece Split-Butterfly Gull-Wing Armored COFFIN Carapace animation:
        //    Phase 1: Optical brow visor tilts forward +32 deg on rails; Phase 2: Port/Stbd gull-wings spread ±84 deg!
        //    Under them the capsule's own lid and its breathing fluid (Hx42LinkDomain.StepHatch).
        if (!hatchSeeded)
        {
            hatchSeeded = true;
            if (aircraft.Ignition && aircraft.speed > 30f) hatch = Hx42LinkDomain.Sealed();   // as Hx42NeuralLink's linked spawn
        }
        if (!PartDetached(canopyPart) && !aircraft.disabled && (aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null || !aircraft.pilots[0].ejected))
        {
            bool safeOnGround = !airborne && aircraft.speed < 3.5f;
            bool wantOpen = safeOnGround && (canopyOverrideMode > 0 || (canopyOverrideMode < 0 && !aircraft.Ignition));
            hatch = Hx42LinkDomain.StepHatch(hatch, wantOpen, dt);
            canopyOpen01 = hatch.Outer;
            ApplySplitCanopyVisuals();
            if (coffinLidHinge != null)
                coffinLidHinge.localRotation = Quaternion.AngleAxis(Hx42LinkDomain.LidAngleDeg(hatch.Inner), coffinLidAxis) * coffinLidRest;
        }

        // 4b) DARPA CRANE-AFC + DBD Plasma Flow Control ionization glow along strake leading-edge electrode rails!
        float absRollDps = aircraft.rb != null
            ? Mathf.Abs(aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity).z * Mathf.Rad2Deg)
            : 0f;
        bool strakeBad = systems != null && systems.StrakeClamp.Clamped;
        float targetPlasma = Hx42Domain.EvaluatePlasmaAfcIntensity(Mathf.Abs(currentAoaDeg), absRollDps, herbstActive, airborne, strakeBad);
        plasmaAfc01 = Mathf.MoveTowards(plasmaAfc01, targetPlasma, 4.5f * dt);
        ApplyPlasmaAfcGlow();

        // 5) Animate serrated 2D/3D TVC paddles and yaw cheeks + standardized AircraftThrustFx plume/shimmer drive.
        ApplyNozzleVisuals();
        UpdateThrustFx(dt);
    }

    private void ApplySplitCanopyVisuals()
    {
        if (canopyLeft != null || canopyRight != null || canopyBrow != null)
        {
            Hx42SplitCanopyPose pose = Hx42Domain.EvaluateSplitCanopy(canopyOpen01);
            if (canopyLeft != null)
                canopyLeft.localRotation = canopyLeftRest * Quaternion.Euler(0f, 0f, +pose.WingRollDeg);
            if (canopyRight != null)
                canopyRight.localRotation = canopyRightRest * Quaternion.Euler(0f, 0f, -pose.WingRollDeg);
            if (canopyBrow != null)
            {
                canopyBrow.localRotation = canopyBrowRest * Quaternion.Euler(+pose.BrowPitchDeg, 0f, 0f);
                canopyBrow.localPosition = canopyBrowRestPos + new Vector3(0f, pose.BrowSlideUpM, pose.BrowSlideFwdM);
            }
        }
        else if (canopyHatch != null)
        {
            canopyHatch.localRotation = canopyRest * Quaternion.Euler(Hx42Domain.CanopyOpenDeg * canopyOpen01, 0f, 0f);
        }
    }

    private void ApplyPlasmaAfcGlow()
    {
        if (plasmaBlock == null || Application.isBatchMode || GameManager.IsHeadless) return;
        bool powered = !aircraft.disabled && aircraft.Ignition;
        float lvl = powered ? plasmaAfc01 : 0f;
        Color em;
        if (lvl < 0.28f)
        {
            // 100% stealth-dark when parked and in normal cruise.
            em = Color.black;
        }
        else
        {
            float active01 = Mathf.Clamp01((lvl - 0.28f) / 0.72f);
            float arc = 0.88f + 0.12f * Mathf.Sin(Time.time * 175f) * Mathf.Cos(Time.time * 63f);
            float gain = Mathf.Lerp(0.05f, 1.85f, active01 * active01) * arc;
            em = new Color(1.1f * gain, 1.85f * gain, 2.85f * gain, 1f);
        }
        ApplyPlasmaRenderer(plasmaAfcRendererL, plasmaSlotL, strakePartL, em);
        ApplyPlasmaRenderer(plasmaAfcRendererR, plasmaSlotR, strakePartR, em);
    }

    private void ApplyPlasmaRenderer(Renderer r, int slot, UnitPart ownerPart, Color em)
    {
        if (r == null || slot < 0 || PartDetached(ownerPart)) return;
        r.GetPropertyBlock(plasmaBlock, slot);
        plasmaBlock.SetColor(ShaderIds.EmissionColor, em);
        r.SetPropertyBlock(plasmaBlock, slot);
    }

    private void UpdateThrustFx(float dt)
    {
        if (thrustFx == null || Application.isBatchMode || GameManager.IsHeadless) return;
        ControlInputs inp = aircraft.GetInputs();
        float throttle = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        bool dead = aircraft.disabled || !aircraft.Ignition;
        float abStart = Hx42Domain.DrySupercruiseThrottleMax;
        float abSpan = Mathf.Max(0.05f, 1f - abStart);

        for (int i = 0; i < 2; i++)
        {
            Turbojet jet = engines != null && i < engines.Length ? engines[i] : null;
            JetNozzle nozzle = nozzles != null && i < nozzles.Length ? nozzles[i] : null;
            bool alive = jet != null && jet.isActiveAndEnabled && !PartDetached(engineParts[i]);
            float rpm = alive ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            float abTarget = 0f;
            if (!dead && alive)
            {
                float nativeAb = AircraftThrustFx.ReadNativeAfterburner(nozzle, out bool hasNativeStage);
                if (hasNativeStage)
                    abTarget = nativeAb;
                else if (streamState.AfterburnerActive && rpm > 0.85f && throttle > abStart)
                    abTarget = Mathf.Clamp01((throttle - abStart) / abSpan);
            }
            float rate = abTarget > visualAbAmount[i] ? 8.5f : 4.8f;
            visualAbAmount[i] = Mathf.MoveTowards(visualAbAmount[i], abTarget, rate * dt);

            thrustFx.SetGroup(i, new AircraftThrustInput(
                throttle: alive ? throttle : 0f,
                afterburner: visualAbAmount[i],
                rpmRatio: rpm,
                airDensity: 0f,
                suppression: streamState.AfterburnerActive ? 1.0f : 0.48f,
                powerFactor: alive ? 1f : 0f,
                isShutDown: dead || !alive));
        }
    }

    internal void OnTurbojetFixedUpdate(Turbojet jet)
    {
        if (aircraft == null || jet == null || engines == null) return;
        int idx = -1;
        for (int i = 0; i < engines.Length; i++)
        {
            if (engines[i] == jet) { idx = i; break; }
        }
        if (idx < 0) return;

        // 1) WS-24C 3-stream adaptive fuel burn & dry IR signature modulation.
        if (baseFuelMin != null && idx < baseFuelMin.Length && baseFuelMin[idx] > 0f)
            jet.fuelConsumptionMin = baseFuelMin[idx] * streamState.DryFuelScale;
        if (baseFuelMax != null && idx < baseFuelMax.Length && baseFuelMax[idx] > 0f)
            jet.fuelConsumptionMax = baseFuelMax[idx] * streamState.DryFuelScale;
        if (nozzles != null && idx < nozzles.Length && nozzles[idx] != null)
        {
            if (baseIrMin != null && idx < baseIrMin.Length && baseIrMin[idx] > 0f)
                nozzles[idx].IRMin = baseIrMin[idx] * streamState.DryIrScale;
            if (baseIrMax != null && idx < baseIrMax.Length && baseIrMax[idx] > 0f)
                nozzles[idx].IRMax = baseIrMax[idx] * streamState.DryIrScale;
        }

        // 2) Apply full ±26° pitch / ±18° yaw flat TVC directly to thrust_direction_L/R using pre-FBW pilot command.
        ControlInputs inputs = aircraft.GetInputs();
        float pCmd = hasCapturedCmd ? capturedPitchCmd : (inputs != null ? inputs.pitch : 0f);
        float yCmd = hasCapturedCmd ? capturedYawCmd : (inputs != null ? inputs.yaw : 0f);
        float rCmd = hasCapturedCmd ? capturedRollCmd : (inputs != null ? inputs.roll : 0f);

        Hx42TvcDeflection def = Hx42Domain.EvaluateTvcDeflection(
            pCmd,
            yCmd,
            rCmd,
            Mathf.Abs(currentAoaDeg),
            aircraft.speed,
            aircraft.radarAlt,
            isPort: idx == 0,
            herbstActive: herbstActive);

        float step = TvcSmoothRate * Time.fixedDeltaTime;
        tvcPitchDeg[idx] = Mathf.MoveTowards(tvcPitchDeg[idx], def.PitchDeg, step);
        tvcYawDeg[idx] = Mathf.MoveTowards(tvcYawDeg[idx], def.YawDeg, step);

        if (thrustTransforms != null && idx < thrustTransforms.Length && thrustTransforms[idx] != null)
            thrustTransforms[idx].localRotation = Quaternion.Euler(tvcPitchDeg[idx], tvcYawDeg[idx], 0f);
    }

    internal void OnFlyByWirePrefix(
        ControlsFilter.FlyByWire fbw,
        ControlInputs inputs,
        ref bool stabilityAssist,
        out FbwRestoreState restore)
    {
        restore = default;
        if (aircraft == null || fbw == null || inputs == null) return;
        if (systems == null) systems = GetComponent<Hx42Systems>();

        bool airborne = aircraft.radarAlt > 2.2f && !aircraft.IsLanded();
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.Extending;
        capturedPitchCmd = inputs.pitch;
        capturedYawCmd = inputs.yaw;
        capturedRollCmd = inputs.roll;
        hasCapturedCmd = true;

        float altM = Mathf.Max(0f, aircraft.transform.position.y - Datum.LocalSeaY);
        float rho = Mathf.Max(0.05f, LevelInfo.GetAirDensity(altM));
        bool strakeClamped = systems != null && systems.StrakeClamp.Clamped;
        float strakeGLimit = systems != null ? systems.StrakeClamp.GLimit : Hx42Domain.AircraftGLimit;

        bool explicitHerbst = airborne && !strakeClamped && aircraft.speed < 360f &&
                              (simHerbstOverride || IsLocalHerbstKeyHeld() || (!IsLocalControlled() && netHerbstOverride));
        bool autoHerbstRequest = !explicitHerbst && EvaluateLocalHerbstRequest(inputs, airborne);

        // Aircraft.accel is already normalized in G units ((dv/dt) / 9.81f); adding Vector3.up yields true proper G.
        Vector3 properAccelG = aircraft.accel + Vector3.up * (Scalar.Pull / Scalar.G);
        float bodyG = aircraft.rb != null ? Vector3.Dot(properAccelG, aircraft.transform.up) : 1f;
        float windG = bodyG;
        Vector3 windLiftDir = aircraft.transform.up;
        if (aircraft.rb != null && aircraft.rb.linearVelocity.sqrMagnitude > 25f)
        {
            Vector3 velNorm = aircraft.rb.linearVelocity.normalized;
            Vector3 proj = Vector3.ProjectOnPlane(aircraft.transform.up, velNorm);
            if (proj.sqrMagnitude > 1e-4f)
            {
                windLiftDir = proj.normalized;
                windG = Vector3.Dot(properAccelG, windLiftDir);
            }
        }
        float rateG = aircraft.rb != null
            ? -aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity).x * aircraft.speed / 9.80665f
            : 0f;
        float currentBodyG = Mathf.Max(bodyG, 0.85f * rateG);
        float currentG = Mathf.Max(Mathf.Max(bodyG, windG), 0.85f * rateG);

        // Energy-efficient corner AoA schedule: hold the 34.5 deg attached-vortex high-authority band down to ~178 m/s
        // so both SL (220 m/s) and FL150 (245 m/s) turns develop full 12G instantaneous turn rate, tapering to 26.5 deg
        // at 140 m/s corner speed and ramping to the 44 deg carefree limit below 95 m/s for slow-speed nose pointing.
        float cornerAoaCap = aircraft.speed >= 140f
            ? Mathf.Lerp(26.5f, 34.5f, Mathf.Clamp01((aircraft.speed - 140f) / 38f))
            : Mathf.Lerp(Hx42Domain.CarefreeAoaLimitDeg, 26.5f, Mathf.Clamp01((aircraft.speed - 95f) / 45f));

        // Auto-Herbst only once the pilot is genuinely out of carefree envelope (slow, at the AoA cap, full aft stick):
        // a full-stick corner pull at high speed stays a G-limited energy-sustaining turn instead of dumping post-stall.
        bool effectiveOverride = explicitHerbst ||
            (autoHerbstRequest && aircraft.speed < 165f && Mathf.Abs(currentAoaDeg) > Hx42Domain.CarefreeAoaLimitDeg - 6f);

        Hx42HerbstSolution sol = Hx42Domain.EvaluateHerbstFbw(
            currentAoaDeg,
            aircraft.speed,
            rho,
            inputs.pitch,
            airborne,
            effectiveOverride,
            strakeClamped,
            strakeGLimit);

        herbstActive = sol.OverrideActive;

        bool deepStallRecover = airborne && !sol.OverrideActive && Mathf.Abs(currentAoaDeg) > sol.EffectiveAlphaLimiterDeg + 2f;
        if (deepStallRecover)
        {
            // Drive real 3D TVC nozzles and tailerons nose-down immediately during post-Herbst stall recovery.
            capturedPitchCmd = sol.ShapedPitchInput;
        }

        if (!fbwBaseCaptured)
        {
            baseFbwAlphaLimiter = Hx42Domain.CarefreeAoaLimitDeg;
            baseFbwAlphaStrength = 0.07f;
            baseFbwGLimit = Mathf.Max(Hx42Domain.AircraftGLimit, fbw.gLimitPositive);
            baseFbwMaxPitchVel = fbw.maxPitchAngularVel;
            fbwBaseCaptured = true;
        }

        restore = new FbwRestoreState
        {
            Active = true,
            HerbstDirect = sol.OverrideActive || deepStallRecover,
            AlphaLimiter = baseFbwAlphaLimiter,
            AlphaStrength = baseFbwAlphaStrength,
            GLimit = baseFbwGLimit,
            MaxPitchVel = baseFbwMaxPitchVel,
            DirectPitch = sol.ShapedPitchInput,
            DirectYaw = deepStallRecover ? 0f : capturedYawCmd,
            DirectRoll = deepStallRecover ? capturedRollCmd * 0.35f : capturedRollCmd,
        };

        cornerAoaCap = Mathf.Min(cornerAoaCap, sol.EffectiveAlphaLimiterDeg);

        // 6th-gen carefree G-command authority curve: 1:1 linear precision inside [-0.50..+1.0] (cruise, approach, PIO recovery),
        // with a smooth high-G knee across [-0.50..-1.0] so an aggressive 85% combat pull commands ~97.5% of carefree G authority.
        float effectivePitchCmd = sol.ShapedPitchInput;
        if (airborne && !sol.OverrideActive && !deepStallRecover && !gearDown &&
            effectivePitchCmd < -0.50f && Mathf.Abs(currentAoaDeg) <= cornerAoaCap)
        {
            float t = Mathf.Clamp01((-effectivePitchCmd - 0.50f) / 0.50f);
            float omt = 1f - t;
            effectivePitchCmd = -(0.50f + 0.50f * (1f - omt * omt * Mathf.Sqrt(omt)));
        }

        fbw.alphaLimiter = sol.OverrideActive ? sol.EffectiveAlphaLimiterDeg : cornerAoaCap;
        fbw.alphaLimiterStrength = sol.OverrideActive ? sol.EffectiveAlphaStrength : 0.09f;
        fbw.gLimitPositive = sol.OverrideActive ? sol.EffectiveGLimit : sol.EffectiveGLimit * 0.985f;
        fbw.maxPitchAngularVel = restore.MaxPitchVel * sol.PitchAuthorityScale;
        inputs.pitch = effectivePitchCmd;

        // Eliminate vanilla 0.5 s pitchAdjuster slew lag on sharp corner pulls without creating PIO when stick centers,
        // and unwind pitchAdjuster cleanly during post-Herbst recovery so vanilla FBW never carries stale nose-up trim.
        if (deepStallRecover)
        {
            fbw.pitchAdjuster = Mathf.MoveTowards(fbw.pitchAdjuster, 0f, 9.0f * Time.fixedDeltaTime);
        }
        else if (airborne && !sol.OverrideActive && !gearDown && effectivePitchCmd < -0.16f &&
                 currentG < sol.EffectiveGLimit - 0.9f && Mathf.Abs(currentAoaDeg) < cornerAoaCap - 2.0f)
        {
            // G-gated onset assist up to GLimit - 0.9 (11.6 G): closes the last 2 G cleanly before handing off to G tracking.
            fbw.pitchAdjuster = Mathf.MoveTowards(fbw.pitchAdjuster, effectivePitchCmd, 7.5f * Time.fixedDeltaTime);
        }

        // Weight-on-wheels / ground-effect landing protection: bleed stale flare trim and de-rotate the nose
        // when the pilot is hands-off so rollout never self-rotates into a tail strike.
        bool nearGroundGearDown = gearDown && (aircraft.radarAlt < 1.5f || aircraft.IsLanded());
        if (nearGroundGearDown && Mathf.Abs(capturedPitchCmd) < 0.08f && !sol.OverrideActive)
            fbw.pitchAdjuster = Mathf.MoveTowards(fbw.pitchAdjuster, 0.10f, 2.5f * Time.fixedDeltaTime);

        if (sol.OverrideActive)
        {
            stabilityAssist = false;
            fbw.limitFactorSmoothed = Mathf.MoveTowards(fbw.limitFactorSmoothed, 0f, 9.0f * Time.fixedDeltaTime);
        }
        else if (fbw.limitFactorSmoothed < 0.999f)
        {
            fbw.limitFactorSmoothed = Mathf.MoveTowards(fbw.limitFactorSmoothed, 1f, 5.5f * Time.fixedDeltaTime);
        }

        if (aircraft.LocalSim && aircraft.rb != null && nearGroundGearDown && !sol.OverrideActive)
        {
            vortexLiftN = 0f;
            if (Mathf.Abs(capturedPitchCmd) < 0.08f)
            {
                float totalMassGnd = EstimateTotalMassKg();
                Vector3 angGnd = aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity);
                float pitchAttDeg = -Mathf.DeltaAngle(0f, aircraft.transform.eulerAngles.x);
                float derotate = pitchAttDeg > 3f ? Mathf.Min(6f, (pitchAttDeg - 3f) * 0.45f) : 0f;
                float pitchTorque = (derotate - angGnd.x * 3.0f) * totalMassGnd;
                if (Mathf.Abs(pitchTorque) > 1f)
                    aircraft.rb.AddRelativeTorque(new Vector3(pitchTorque, 0f, 0f), ForceMode.Force);
            }
        }
        else if (aircraft.LocalSim && aircraft.rb != null && airborne)
        {
            // In ComplexPhysics aircraft.rb.mass is only the root fuselage part (~3.4 t); scale aerodynamic & 3D TVC
            // forces/torques against total live airframe mass (~18.3 t at half fuel) so authority is physically consistent.
            float totalMass = EstimateTotalMassKg();
            float q = 0.5f * rho * aircraft.speed * aircraft.speed;
            Vector3 localAngVel = aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity);

            // Active 5-louver strake + CRANE-AFC vortex lift boost across the 60.5 m^2 FSW+strake planform (G-capped to EffectiveGLimit).
            if (sol.VortexLiftBoost01 > 0.001f && aircraft.speed > 26f)
            {
                float liftSign = currentAoaDeg >= 0f ? 1f : -1f;
                // Attached strake + DARPA CRANE circulation-control vortex recovers leading-edge suction (wind-axis lift)
                // up to 35 deg AoA, transitioning smoothly to flat-plate body-normal force in post-stall Herbst (> 47 deg).
                float postStallBlend = sol.OverrideActive
                    ? 1f
                    : Mathf.Lerp(0.18f, 1f, Mathf.Clamp01((Mathf.Abs(currentAoaDeg) - 35f) / 12f));
                Vector3 forceDir = Vector3.Slerp(windLiftDir, aircraft.transform.up, postStallBlend).normalized;

                // Subtract previous tick's vortex G contribution so closed-loop top-off reaches target G without self-attenuating.
                float prevVortexG = totalMass > 1f ? vortexLiftN / (totalMass * 9.80665f) : 0f;
                float prevBodyComp = Mathf.Max(0.25f, Vector3.Dot(forceDir, aircraft.transform.up));
                float prevWindComp = Mathf.Max(0.25f, Vector3.Dot(forceDir, windLiftDir));

                float signedBodyG = liftSign * bodyG;
                float signedWindG = liftSign * windG;
                float baseBodyG = Mathf.Max(signedBodyG - prevVortexG * prevBodyComp, 0.82f * liftSign * rateG - 0.5f * prevVortexG);
                float baseWindG = signedWindG - prevVortexG * prevWindComp;

                float pullDemand01 = sol.OverrideActive
                    ? 1f
                    : Mathf.Clamp01(Mathf.Max(0.35f, -effectivePitchCmd));
                // Protect structural wing-bending G at (GLimit - 0.45) while letting wind-axis centripetal G reach (GLimit - 0.15).
                float maxByBodyG = ((sol.EffectiveGLimit - 0.45f) * pullDemand01 - baseBodyG) / prevBodyComp;
                float maxByWindG = ((sol.EffectiveGLimit - 0.15f) * pullDemand01 - baseWindG) / prevWindComp;
                float gHeadroom = Mathf.Clamp(Mathf.Min(maxByBodyG, maxByWindG), 0f, 5.2f);

                float rawLiftN = q * Hx42Domain.WingAreaM2 * sol.VortexLiftBoost01;
                float extraLiftN = Mathf.Min(totalMass * gHeadroom * 9.80665f, rawLiftN);
                // Fast 32 G/s unload vs smooth 8.5 G/s onset prevents G spikes when airspeed or base wing lift rises.
                float slewRateG = extraLiftN < vortexLiftN ? 32f : 8.5f;
                vortexLiftN = Mathf.MoveTowards(vortexLiftN, extraLiftN, totalMass * 9.80665f * slewRateG * Time.fixedDeltaTime);
                if (vortexLiftN > 100f)
                    aircraft.rb.AddForce(forceDir * (liftSign * vortexLiftN), ForceMode.Force);
            }
            else
            {
                vortexLiftN = 0f;
            }

            // Symmetric canted twin-fin rudder toe-in airbrake drag (supplements split drag-rudders when slowing for J-turn).
            if (rudderToeDeg > 1f && aircraft.rb.linearVelocity.sqrMagnitude > 16f)
            {
                float toeFrac = rudderToeDeg / Hx42Domain.CantedRudderAirbrakeToeDeg;
                float brakeN = q * 0.55f * toeFrac;
                aircraft.rb.AddForce(-aircraft.rb.linearVelocity.normalized * brakeN, ForceMode.Force);
            }

            // Honest post-stall induced drag energy bleed strictly above 44 deg attached-vortex corner AoA.
            if (sol.InducedDragDecelMps2 > 0.05f && aircraft.rb.linearVelocity.sqrMagnitude > 4f)
            {
                Vector3 dragDir = -aircraft.rb.linearVelocity.normalized;
                aircraft.rb.AddForce(dragDir * (totalMass * sol.InducedDragDecelMps2), ForceMode.Force);
            }

            if (sol.OverrideActive)
            {
                // Physically scaled 3D TVC + DARPA CRANE/DBD Plasma post-stall moments (twin 178 kN WS-24C @ ±28°/±20°)
                // with deadbeat rate damping so the aircraft snaps cleanly to 90-95 deg AoA and reverses 180 deg in < 3.2 s.
                float thrustFactor = Mathf.Max(0.55f, ComputeThrustAuthorityFactor());
                float pitchTorque = (sol.ShapedPitchInput * 31.0f * thrustFactor - localAngVel.x * 14.2f) * totalMass;
                float yawTorque = (capturedYawCmd * 34.0f * thrustFactor * Mathf.Max(0.65f, sol.HerbstYawTorqueScale) - localAngVel.y * 9.8f) * totalMass;
                float rollTorque = (-capturedRollCmd * 11.5f * thrustFactor - localAngVel.z * 6.6f) * totalMass;
                aircraft.rb.AddRelativeTorque(new Vector3(pitchTorque, yawTorque, rollTorque), ForceMode.Force);
            }
            else if (deepStallRecover)
            {
                // Automatic post-Herbst deep-stall recovery: 3D TVC + DBD plasma vectors nose-down cleanly below carefree AoA
                // with deadbeat 3-axis rate damping so releasing Herbst at 95 deg AoA never hangs in a flat stall.
                float thrustFactor = Mathf.Max(0.50f, ComputeThrustAuthorityFactor());
                float alphaSign = currentAoaDeg >= 0f ? 1f : -1f;
                float recover01 = Mathf.Clamp01((Mathf.Abs(currentAoaDeg) - sol.EffectiveAlphaLimiterDeg) / 16f);
                float pitchTorque = (alphaSign * recover01 * 28.0f * thrustFactor - localAngVel.x * 12.5f) * totalMass;
                float yawTorque = -localAngVel.y * 9.2f * totalMass;
                float rollTorque = -localAngVel.z * 6.2f * totalMass;
                aircraft.rb.AddRelativeTorque(new Vector3(pitchTorque, yawTorque, rollTorque), ForceMode.Force);
            }
            else
            {
                // Active 3D TVC + DARPA CRANE-AFC pitch/yaw/roll vectoring across ALL flight regimes (low, corner, supersonic)
                // with deadbeat rate-command tracking and gentle neutral-stick damping strictly when |pitchCmd| < 0.08f.
                float regimeScale = gearDown ? 0.22f : (strakeClamped ? 0.35f : 1.0f);
                float thrustFactor = Mathf.Max(0.45f, ComputeThrustAuthorityFactor());

                float pitchTorque;
                if (Mathf.Abs(capturedPitchCmd) >= 0.08f)
                {
                    float pitchCmdForRate = capturedPitchCmd < 0f ? effectivePitchCmd : capturedPitchCmd;
                    float windGCap = sol.EffectiveGLimit - 0.15f;
                    float bodyGCap = sol.EffectiveGLimit - 0.45f;
                    float maxG = pitchCmdForRate < 0f ? windGCap : Mathf.Min(4.8f, bodyGCap);
                    float effSpeed = Mathf.Max(aircraft.speed, 108f);
                    float targetPitchRad = Mathf.Clamp(pitchCmdForRate * (maxG * 9.80665f) / effSpeed, -1.40f, 1.05f);
                    float absAoa = Mathf.Abs(currentAoaDeg);
                    bool pullingIntoAoa = absAoa > 4f && pitchCmdForRate * (-Mathf.Sign(currentAoaDeg)) > 0f;
                    float rateErr = targetPitchRad - localAngVel.x;
                    if (pullingIntoAoa)
                    {
                        bool increasingAoa = rateErr * (-Mathf.Sign(currentAoaDeg)) > 0f;
                        if (increasingAoa)
                        {
                            float aoaHeadroom = 1f - Mathf.Clamp01((absAoa - (cornerAoaCap - 3f)) / 3f);
                            rateErr *= aoaHeadroom;
                        }
                        else if (absAoa <= cornerAoaCap && currentBodyG <= bodyGCap)
                        {
                            // Never brake an already-established turn while inside both AoA and structural G limits.
                            rateErr *= 0.22f;
                        }
                    }
                    pitchTorque = Mathf.Clamp(rateErr * 16.5f, -18.5f, 18.5f) * thrustFactor * regimeScale * totalMass;

                    // Hard envelope protection: restoring moments if AoA exceeds the corner cap or structural body G approaches GLimit.
                    if (pullingIntoAoa && absAoa > cornerAoaCap)
                        pitchTorque += Mathf.Sign(currentAoaDeg) * Mathf.Min(12f, (absAoa - cornerAoaCap) * 1.4f) * totalMass;
                    if (pitchCmdForRate < 0f && (currentBodyG > bodyGCap || currentG > windGCap + 0.1f))
                    {
                        float overG = Mathf.Max(currentBodyG - bodyGCap, currentG - (windGCap + 0.1f));
                        pitchTorque += Mathf.Min(14f, overG * 3.5f) * totalMass;
                    }
                }
                else
                {
                    // Gentle neutral-stick rate damping only when |capturedPitchCmd| < 0.08f (never fights pilot inputs!).
                    pitchTorque = -localAngVel.x * 4.8f * totalMass;
                }

                float rollTorque;
                if (Mathf.Abs(capturedRollCmd) >= 0.06f && aircraft.speed > 42f)
                {
                    float rollSpdEnv = Mathf.Clamp01((aircraft.speed - 42f) / 70f) * (1f - 0.32f * Mathf.Clamp01(currentMach - 1.35f));
                    float rollCmd = Hx42Domain.ShapeStick(capturedRollCmd, 0.06f);
                    float targetRollRad = -rollCmd * 6.45f * rollSpdEnv * regimeScale; // 369 deg/s crisp snap-roll!
                    rollTorque = Mathf.Clamp((targetRollRad - localAngVel.z) * 7.2f, -26.0f, 26.0f) * totalMass;
                }
                else
                {
                    rollTorque = -localAngVel.z * 5.4f * totalMass;
                }

                float yawTorque = 0f;
                if (Mathf.Abs(capturedYawCmd) >= 0.08f)
                {
                    float targetYawRad = Hx42Domain.ShapeStick(capturedYawCmd, 0.08f) * 1.85f * regimeScale;
                    yawTorque = Mathf.Clamp((targetYawRad - localAngVel.y) * 7.5f, -15.0f, 15.0f) * thrustFactor * totalMass;
                }
                else if (Mathf.Abs(capturedPitchCmd) < 0.08f)
                {
                    yawTorque = -localAngVel.y * 3.2f * totalMass;
                }

                if (Mathf.Abs(pitchTorque) > 1f || Mathf.Abs(yawTorque) > 1f || Mathf.Abs(rollTorque) > 1f)
                    aircraft.rb.AddRelativeTorque(new Vector3(pitchTorque, yawTorque, rollTorque), ForceMode.Force);
            }
        }
    }

    internal static void OnFlyByWirePostfix(ControlsFilter.FlyByWire fbw, ControlInputs inputs, FbwRestoreState restore)
    {
        if (!restore.Active || fbw == null) return;
        fbw.alphaLimiter = restore.AlphaLimiter;
        fbw.alphaLimiterStrength = restore.AlphaStrength;
        fbw.gLimitPositive = restore.GLimit;
        fbw.maxPitchAngularVel = restore.MaxPitchVel;

        // In active Herbst post-stall mode, pass direct surface throw to tailerons/rudders/drag-rudders so
        // vanilla FBW's 1 rad/s yaw clamp and pitchAdjuster integrator cannot starve post-stall control authority.
        if (restore.HerbstDirect && inputs != null)
        {
            inputs.pitch = restore.DirectPitch;
            inputs.yaw = restore.DirectYaw;
            inputs.roll = restore.DirectRoll;
        }
    }

    private float EstimateTotalMassKg()
    {
        if (aircraft != null && aircraft.partLookup != null && aircraft.partLookup.Count > 0)
        {
            float liveMass = 0f;
            for (int i = 0; i < aircraft.partLookup.Count; i++)
            {
                UnitPart part = aircraft.partLookup[i];
                if (part != null && !part.IsDetached()) liveMass += part.mass;
            }
            if (liveMass > 4000f) return liveMass;
        }
        float fuelFrac = aircraft != null ? Mathf.Clamp01(aircraft.NetworkfuelLevel) : 0.5f;
        float estimated = Hx42Domain.EmptyMassKg + Hx42Domain.FuelInternalKg * fuelFrac;
        return aircraft != null && aircraft.rb != null ? Mathf.Max(aircraft.rb.mass, estimated) : estimated;
    }

    private bool IsLocalHerbstKeyHeld()
    {
        if (!IsLocalControlled() || !AoaLimiterController.CanReadPilotInput(aircraft)) return false;
        Hx42Settings cfg = Hx42Settings.Current;
        return cfg != null && cfg.HerbstOverrideKey != null &&
               cfg.HerbstOverrideKey.Value != KeyCode.None && Input.GetKey(cfg.HerbstOverrideKey.Value);
    }

    private float ComputeThrustAuthorityFactor()
    {
        if (engines == null || engines.Length == 0) return 0f;
        float sum = 0f;
        for (int i = 0; i < engines.Length; i++)
        {
            if (engines[i] == null || PartDetached(engineParts[i])) continue;
            float rpm = Mathf.Clamp01(engines[i].GetRPMRatio());
            if (rpm > 0.15f) sum += rpm;
        }
        float avg = sum / engines.Length;
        float abBoost = streamState.AfterburnerActive ? 1.25f : 1.0f;
        return Mathf.Clamp(avg * abBoost, 0f, 1.35f);
    }

    private bool EvaluateLocalHerbstRequest(ControlInputs inputs, bool airborne)
    {
        bool isLocal = IsLocalControlled();
        bool canRead = isLocal && AoaLimiterController.CanReadPilotInput(aircraft);
        Hx42Settings cfg = Hx42Settings.Current;
        bool keyHeld = canRead && cfg != null && cfg.HerbstOverrideKey != null &&
                       cfg.HerbstOverrideKey.Value != KeyCode.None && Input.GetKey(cfg.HerbstOverrideKey.Value);
        bool autoAssist = cfg != null && cfg.AutoHerbstAssist != null && cfg.AutoHerbstAssist.Value;
        float pitch = inputs != null ? inputs.pitch : 0f;
        return Hx42Domain.ResolveHerbstRequest(
            simHerbstOverride,
            isLocal,
            canRead,
            keyHeld,
            autoAssist,
            pitch,
            currentAoaDeg,
            aircraft.speed,
            airborne,
            netHerbstOverride);
    }

    private float ReadGearFoldAmount(bool gearDown)
    {
        if (landingGears == null || landingGears.Length == 0) return gearDown ? 0f : 1f;
        float sum = 0f;
        int count = 0;
        for (int i = 0; i < landingGears.Length; i++)
        {
            if (landingGears[i] == null) continue;
            sum += Mathf.Clamp01(landingGears[i].foldAmount);
            count++;
        }
        return count > 0 ? sum / count : (gearDown ? 0f : 1f);
    }

    private void ApplyVentralFinRotation()
    {
        if (ventralFin == null || PartDetached(ventralFinPart)) return;
        // Modeled vertical (-Y) at identity; Euler(0, 0, -90) folds flat to port (-X) when gear is down.
        float angleZ = Hx42Domain.VentralFinFoldDeg * (1f - ventralFinDeployed01);
        ventralFin.localRotation = ventralFinRest * Quaternion.Euler(0f, 0f, angleZ);
    }

    private void ApplyVortexVanes()
    {
        float deg = Hx42Domain.VortexVaneMaxDeg * vaneOpen01;
        Quaternion offset = Quaternion.Euler(deg, 0f, 0f);
        if (vortexVanesL != null && !PartDetached(strakePartL))
        {
            for (int i = 0; i < vortexVanesL.Length; i++)
            {
                if (vortexVanesL[i] == null) continue;
                Quaternion rest = vortexVanesRestL != null && i < vortexVanesRestL.Length ? vortexVanesRestL[i] : Quaternion.identity;
                vortexVanesL[i].localRotation = rest * offset;
            }
        }
        if (vortexVanesR != null && !PartDetached(strakePartR))
        {
            for (int i = 0; i < vortexVanesR.Length; i++)
            {
                if (vortexVanesR[i] == null) continue;
                Quaternion rest = vortexVanesRestR != null && i < vortexVanesRestR.Length ? vortexVanesRestR[i] : Quaternion.identity;
                vortexVanesR[i].localRotation = rest * offset;
            }
        }
    }

    private void ApplyNozzleVisuals()
    {
        ControlInputs inputs = aircraft.GetInputs();
        float throttle = inputs != null ? inputs.throttle : 0f;
        bool abLit = streamState.AfterburnerActive && aircraft.Ignition && !aircraft.disabled;
        float ab01 = abLit ? Mathf.Clamp01((throttle - Hx42Domain.DrySupercruiseThrottleMax) / (1f - Hx42Domain.DrySupercruiseThrottleMax)) : 0f;

        // Subtle nozzle exit aperture expansion in reheat (upper/lower serrated paddles spread ±4 deg).
        float apertureDeg = Mathf.Lerp(-3.5f, 4.0f, ab01);
        for (int i = 0; i < 2; i++)
        {
            if (PartDetached(engineParts[i])) continue;
            float pDeg = tvcPitchDeg[i];
            float yDeg = tvcYawDeg[i];
            if (paddleUp != null && i < paddleUp.Length && paddleUp[i] != null)
                paddleUp[i].localRotation = paddleUpRest[i] * Quaternion.Euler(pDeg - apertureDeg, 0f, 0f);
            if (paddleLo != null && i < paddleLo.Length && paddleLo[i] != null)
                paddleLo[i].localRotation = paddleLoRest[i] * Quaternion.Euler(pDeg + apertureDeg, 0f, 0f);
            if (yawCheeks != null && i < yawCheeks.Length && yawCheeks[i] != null)
                yawCheeks[i].localRotation = yawCheeksRest[i] * Quaternion.Euler(0f, yDeg, 0f);
        }
    }

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        if (aircraft == null) return;

        Turbojet[] donorJets = aircraft.GetComponentsInChildren<Turbojet>(true);
        if (donorJets == null || donorJets.Length == 0)
            throw new InvalidOperationException("HX-42 donor Multirole1 has no Turbojet components.");

        JetNozzle templateNozzle = aircraft.GetComponentInChildren<JetNozzle>(true);

        AeroPart engPartL = ResolveAeroPart(nodes, "BS_HX42_Engine_L", aircraft);
        AeroPart engPartR = ResolveAeroPart(nodes, "BS_HX42_Engine_R", aircraft);
        AeroPart intakeL = ResolveAeroPart(nodes, "BS_HX42_Intake_L", aircraft);
        AeroPart intakeR = ResolveAeroPart(nodes, "BS_HX42_Intake_R", aircraft);

        Transform thrustL = EnsureTransform(nodes, "thrust_direction_L", engPartL.transform, aircraft.transform, new Vector3(-1.04f, -0.02f, -5.45f));
        Transform thrustR = EnsureTransform(nodes, "thrust_direction_R", engPartR.transform, aircraft.transform, new Vector3(1.04f, -0.02f, -5.45f));
        // Seat thrust_direction_L/R directly at the TVC paddle hinge (z_local = -1.35 m aft of engine origin, x=17.85 m)
        // so the vectoring thrust axis and afterburner plume share the exact kinematic pivot of the serrated 2D TVC paddles.
        if (nodes.TryGetValue("BS_HX42_NozzlePaddle_Up_L", out Transform pUpL) && pUpL != null &&
            nodes.TryGetValue("BS_HX42_NozzlePaddle_Lo_L", out Transform pLoL) && pLoL != null)
            thrustL.position = 0.5f * (pUpL.position + pLoL.position);
        if (nodes.TryGetValue("BS_HX42_NozzlePaddle_Up_R", out Transform pUpR) && pUpR != null &&
            nodes.TryGetValue("BS_HX42_NozzlePaddle_Lo_R", out Transform pLoR) && pLoR != null)
            thrustR.position = 0.5f * (pUpR.position + pLoR.position);
        Transform abVisL = nodes.TryGetValue("BS_HX42_Afterburner_L", out Transform al) ? al : null;
        Transform abVisR = nodes.TryGetValue("BS_HX42_Afterburner_R", out Transform ar) ? ar : null;

        // Ensure exactly two WS-24C Turbojet engines (port & starboard).
        Turbojet jetL = donorJets[0];
        Turbojet jetR = donorJets.Length >= 2 ? donorJets[1] : Object.Instantiate(jetL, engPartR.transform, false);
        for (int i = 2; i < donorJets.Length; i++)
            if (donorJets[i] != null) Object.DestroyImmediate(donorJets[i].gameObject);

        jetL.name = "WS24C_Engine_L";
        jetR.name = "WS24C_Engine_R";
        jetL.transform.SetParent(engPartL.transform, false);
        jetR.transform.SetParent(engPartR.transform, false);
        jetL.transform.SetPositionAndRotation(thrustL.position, aircraft.transform.rotation);
        jetR.transform.SetPositionAndRotation(thrustR.position, aircraft.transform.rotation);

        JetNozzle nozL = BindNozzle(jetL, engPartL, thrustL, abVisL, templateNozzle, "HX42_Nozzle_L", out Transform fitL, out Renderer flameL, out Renderer linerL);
        JetNozzle nozR = BindNozzle(jetR, engPartR, thrustR, abVisR, templateNozzle, "HX42_Nozzle_R", out Transform fitR, out Renderer flameR, out Renderer linerR);

        // The donor's own pair still belongs to engine parts that are gone, and would throw as the aircraft spawns.
        foreach (JetNozzle old in aircraft.GetComponentsInChildren<JetNozzle>(true))
            if (old != nozL && old != nozR) Object.DestroyImmediate(old.gameObject);

        ConfigureWs24cTurbojet(jetL, aircraft, engPartL, intakeL, nozL);
        ConfigureWs24cTurbojet(jetR, aircraft, engPartR, intakeR, nozR);

        var liveNozzles = new List<JetNozzle>(2);
        if (nozL != null) liveNozzles.Add(nozL);
        if (nozR != null) liveNozzles.Add(nozR);
        aircraft.nozzles = liveNozzles.ToArray();

        Hx42Propulsion prop = aircraft.gameObject.AddComponent<Hx42Propulsion>();
        prop.aircraft = aircraft;
        prop.engines = new[] { jetL, jetR };
        prop.nozzles = new[] { nozL, nozR };
        prop.thrustTransforms = new[] { thrustL, thrustR };
        prop.afterburnerFits = new[] { fitL, fitR };
        prop.afterburnerFlames = new[] { flameL, flameR };
        prop.afterburnerLiners = new[] { linerL, linerR };
        prop.baseFuelMin = new[] { jetL.fuelConsumptionMin, jetR.fuelConsumptionMin };
        prop.baseFuelMax = new[] { jetL.fuelConsumptionMax, jetR.fuelConsumptionMax };
        prop.baseIrMin = new[] { nozL != null ? nozL.IRMin : 0f, nozR != null ? nozR.IRMin : 0f };
        prop.baseIrMax = new[] { nozL != null ? nozL.IRMax : 0f, nozR != null ? nozR.IRMax : 0f };
        prop.paddleUp = new[] { NodeOrNull(nodes, "BS_HX42_NozzlePaddle_Up_L"), NodeOrNull(nodes, "BS_HX42_NozzlePaddle_Up_R") };
        prop.paddleLo = new[] { NodeOrNull(nodes, "BS_HX42_NozzlePaddle_Lo_L"), NodeOrNull(nodes, "BS_HX42_NozzlePaddle_Lo_R") };
        prop.yawCheeks = new[] { NodeOrNull(nodes, "BS_HX42_NozzleYaw_L"), NodeOrNull(nodes, "BS_HX42_NozzleYaw_R") };
        prop.vortexVanesL = CollectVanes(nodes, "BS_HX42_VortexVane_L");
        prop.vortexVanesR = CollectVanes(nodes, "BS_HX42_VortexVane_R");
        prop.leFlapL = NodeOrNull(nodes, "BS_HX42_LEFlap_L");
        prop.leFlapR = NodeOrNull(nodes, "BS_HX42_LEFlap_R");
        prop.rudderL = NodeOrNull(nodes, "BS_HX42_Rudder_L");
        prop.rudderR = NodeOrNull(nodes, "BS_HX42_Rudder_R");
        prop.ventralFin = NodeOrNull(nodes, "BS_HX42_VentralFin");
        prop.canopyHatch = NodeOrNull(nodes, "Canopy");
        prop.canopyLeft = NodeOrNull(nodes, "Canopy_L");
        prop.canopyRight = NodeOrNull(nodes, "Canopy_R");
        prop.canopyBrow = NodeOrNull(nodes, "Canopy_Brow");
        prop.coffinLidHinge = NodeOrNull(nodes, "Coffin_LidHinge");
        Transform pL = NodeOrNull(nodes, "BS_HX42_PlasmaAFC_L");
        Transform pR = NodeOrNull(nodes, "BS_HX42_PlasmaAFC_R");
        prop.plasmaAfcRendererL = pL != null ? pL.GetComponent<Renderer>() : null;
        prop.plasmaAfcRendererR = pR != null ? pR.GetComponent<Renderer>() : null;
        prop.landingGears = aircraft.GetComponentsInChildren<LandingGear>(true);
    }

    private static JetNozzle BindNozzle(
        Turbojet jet,
        AeroPart part,
        Transform thrustTf,
        Transform afterburnerVis,
        JetNozzle template,
        string name,
        out Transform fitTransform,
        out Renderer flameRenderer,
        out Renderer linerRenderer)
    {
        fitTransform = null;
        flameRenderer = null;
        linerRenderer = null;
        JetNozzle existing = jet.GetComponentInChildren<JetNozzle>(true);
        if (existing == null && template != null)
            existing = Object.Instantiate(template, thrustTf, false);
        if (existing == null) return null;

        existing.name = name;
        existing.transform.SetParent(thrustTf, false);
        existing.transform.localPosition = Vector3.zero;
        existing.transform.localRotation = Quaternion.identity;
        existing.part = part;
        existing.turbojet = jet;
        existing.engine = jet.gameObject;
        existing.thrustTransform = thrustTf;
        existing.thrustProportion = 1f;
        // Hx42Propulsion drives full ±26°/±18° TVC directly on thrust_direction_L/R + paddles.
        existing.vectorTransforms = Array.Empty<Transform>();

        if (existing.afterburners != null && existing.afterburners.Length > 0 && existing.afterburners[0] != null)
        {
            JetNozzle.Afterburner ab = existing.afterburners[0];
            ab.throttleStart = Hx42Domain.DrySupercruiseThrottleMax;
            ab.throttleEnd = 1.0f;
            ab.thrust = Hx42Domain.AfterburnerDeltaKn * 1000f;
            ab.thrustDirection = thrustTf;
            ab.flameBrightness = FlameBrightness;
            FitFlatFlame(ab, thrustTf, afterburnerVis, out fitTransform, out flameRenderer, out linerRenderer);
        }
        return existing;
    }

    private static void FitFlatFlame(
        JetNozzle.Afterburner stage,
        Transform thrustTf,
        Transform afterburnerVis,
        out Transform fitTransform,
        out Renderer flameRenderer,
        out Renderer linerRenderer)
    {
        fitTransform = null;
        flameRenderer = null;
        linerRenderer = null;
        // Keep static Blender afterburner cone disabled & cleared so only the clean animated shock-diamond
        // native JetNozzle plume + glowing nozzle liner renders cleanly inside the flat 2D TVC shroud.
        if (afterburnerVis != null)
        {
            if (afterburnerVis.TryGetComponent(out Renderer abR) && abR != null) abR.enabled = false;
            if (afterburnerVis.TryGetComponent(out MeshFilter abMf) && abMf != null) abMf.sharedMesh = null;
        }

        Renderer flame = stage.flameRenderer;
        if (flame == null || thrustTf == null) return;
        float sx = FlatNozzleWidthM / StockNozzleExitM;
        float sy = FlatNozzleHeightM / StockNozzleExitM;
        float sz = 1.15f;

        Transform fit = new GameObject("HX42_FlatAB_Fit").transform;
        fit.SetParent(thrustTf, false);
        // thrust_direction_L/R sits at the TVC paddle hinge (x=17.85 m); offset -0.82 m aft along -Z so both
        // the glowing ceramic liner and shock-diamond core ride dead-center between the upper/lower serrated paddles!
        fit.localPosition = new Vector3(0f, 0f, -0.82f);
        fit.localRotation = Quaternion.identity;
        fit.localScale = new Vector3(sx, sy, sz);
        fitTransform = fit;

        flame.transform.SetParent(fit, false);
        if (flame.TryGetComponent(out MeshFilter flameMf) && flameMf != null && flameMf.sharedMesh != null)
        {
            Bounds b = flameMf.sharedMesh.bounds;
            flame.transform.localPosition = new Vector3(-b.center.x, -b.center.y, -b.max.z);
        }
        else
        {
            flame.transform.localPosition = Vector3.zero;
        }
        flame.transform.localRotation = Quaternion.identity;
        flame.enabled = false;
        flameRenderer = flame;

        if (stage.nozzleGlowRenderer != null)
        {
            stage.nozzleGlowRenderer.transform.SetParent(fit, false);
            stage.nozzleGlowRenderer.transform.localPosition = Vector3.zero;
            stage.nozzleGlowRenderer.transform.localRotation = Quaternion.identity;
            stage.nozzleGlowRenderer.enabled = true;
            linerRenderer = stage.nozzleGlowRenderer;
        }
    }

    private static void ConfigureWs24cTurbojet(
        Turbojet jet,
        Aircraft aircraft,
        AeroPart enginePart,
        AeroPart intakePart,
        JetNozzle nozzle)
    {
        jet.maxThrust = Hx42Domain.DryThrustPerEngineKn * 1000f;
        jet.throttleRemap = new Vector2(0f, Hx42Domain.DrySupercruiseThrottleMax);
        jet.maxSpeed = Hx42Domain.MaxAirspeedMps;
        jet.thrustVectoringMaxAirspeed = Hx42Domain.TvcMaxAirspeedMps;
        jet.thrustVectoring = Vector3.zero; // driven by Hx42Propulsion at full ±26°/±18°
        jet.minDensity = 0.008f;

        // Calibrated WS-24C altitude thrust curve: delivers Mach 2.00-2.07 dry supercruise at FL450 (13.7 km)
        // and Mach 2.35 AB dash with clean service ceiling to 20.7 km (68,000 ft).
        jet.altitudeThrust = new AnimationCurve(
            new Keyframe(0f, 1.00f),
            new Keyframe(6000f, 1.04f),
            new Keyframe(11000f, 1.18f),
            new Keyframe(13700f, 1.32f),
            new Keyframe(17500f, 1.12f),
            new Keyframe(20700f, 0.78f),
            new Keyframe(24000f, 0.08f));

        if (GameRefs.AircraftRefs.TurbojetAircraftRef != null)
            GameRefs.AircraftRefs.TurbojetAircraftRef(jet) = aircraft;
        if (GameRefs.AircraftRefs.TurbojetNozzlesRef != null)
            GameRefs.AircraftRefs.TurbojetNozzlesRef(jet) = nozzle != null ? new[] { nozzle } : Array.Empty<JetNozzle>();
        if (GameRefs.AircraftRefs.TurbojetVectoringTransformsRef != null)
            GameRefs.AircraftRefs.TurbojetVectoringTransformsRef(jet) = Array.Empty<Transform>();
        GameRefs.AircraftRefs.TurbojetCriticalParts?.SetValue(jet,
            intakePart != null && intakePart != enginePart
                ? new UnitPart[] { enginePart, intakePart }
                : new UnitPart[] { enginePart });
        if (GameRefs.AircraftRefs.TurbojetControlInputsRef != null)
            GameRefs.AircraftRefs.TurbojetControlInputsRef(jet) = aircraft.GetInputs();

        float maxRpm = Mathf.Max(1f, jet.GetMaxRPM());
        jet.startupRate = Mathf.Max(jet.startupRate, maxRpm * 0.42f);
        jet.spoolRate = Mathf.Max(jet.spoolRate, maxRpm * 1.45f);
    }

    private static Transform[] CollectVanes(Dictionary<string, Transform> nodes, string prefix)
    {
        var list = new List<Transform>(5);
        for (int i = 1; i <= 5; i++)
        {
            Transform t = NodeOrNull(nodes, prefix + i);
            if (t != null) list.Add(t);
        }
        return list.ToArray();
    }

    private static Transform NodeOrNull(Dictionary<string, Transform> nodes, string key) =>
        nodes != null && nodes.TryGetValue(key, out Transform t) ? t : null;

    private static Transform EnsureTransform(
        Dictionary<string, Transform> nodes,
        string key,
        Transform parent,
        Transform root,
        Vector3 localFallback)
    {
        if (nodes != null && nodes.TryGetValue(key, out Transform existing) && existing != null)
        {
            existing.SetParent(parent, true);
            return existing;
        }
        var go = new GameObject(key);
        go.transform.SetParent(parent, false);
        go.transform.position = root.TransformPoint(localFallback);
        go.transform.rotation = root.rotation;
        if (nodes != null) nodes[key] = go.transform;
        return go.transform;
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
}
