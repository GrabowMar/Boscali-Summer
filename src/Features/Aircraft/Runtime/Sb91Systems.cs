using System;
using System.Collections.Generic;
using System.Text;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using Cysharp.Threading.Tasks;
using NuclearOption.MissionEditorScripts;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Full carrier and airframe systems controller for the SB-91 Needletail:
/// 1. ICarrierBay implementation (two belly fighter berths + two stern UCAV drone bays) with launch,
///    datalink recovery, 90 s rearm/refuel, carried mass/drag updates, and owner boarding via UnitControlState.
/// 2. Exact mechanical articulation matching sb91_moves.py / sb91_pose.py / sb91_bays.py / sb91_engines.py:
///    36 contour fingers, 2-link IK catch arms + aiming jacks + 4 talons + 20 deg aside swing, boarding hoods,
///    guide lamps, stern flaps + 720 deg reels + 22 m drogue baskets + cable renderers, blown slats,
///    inner-engine sleep shutters/lids + fan rotation, landing gear jack aiming, and wing-sweep ops clamp (<= 25 deg).
/// 3. Dual point-defense IR lasers (Laser_N ventral, Laser_B dorsal) — NO guns per approved design.
/// </summary>
internal sealed class Sb91Systems : MonoBehaviour, ICarrierBay
{
    private const float DeckHoldSeconds = 1.1f;
    private const float LaunchTimeoutSeconds = 30f;

    // Exact slat hinge directions from sb91_axes.json mapped to Unity (x=y_g, y=z_g, z=-x_g).
    private static readonly Vector3 SlatAxisR = new Vector3(+15.071f, -0.2656f, -3.9843f).normalized;
    private static readonly Vector3 SlatAxisL = new Vector3(+15.071f, +0.2656f, +3.9843f).normalized;
    private static readonly Vector3 SlatOutAxisR = new Vector3(+7.321f, -0.1290f, -1.9355f).normalized;
    private static readonly Vector3 SlatOutAxisL = new Vector3(+7.321f, +0.1290f, +1.9355f).normalized;

    // Talon diagonal directions in generator frame matching sb91_pose.py ((1,1),(1,-1),(-1,1),(-1,-1)).
    private static readonly Vector3[] TalonAxesUnity = BuildTalonAxes();

    private static readonly Color GuideGreenOn = new Color(0.14f, 0.96f, 0.34f);
    private static readonly Color GuideAmberOn = new Color(1.00f, 0.62f, 0.08f);
    private static readonly Color GuideRedOn = new Color(1.00f, 0.14f, 0.10f);
    private static readonly Color GuideOff = new Color(0.05f, 0.06f, 0.06f);

    [SerializeField] private Aircraft aircraft;

    // Belly fighter bays (0 = F, 1 = A).
    [SerializeField] private Transform[] armTurn = new Transform[2];
    [SerializeField] private Transform[] armUpper = new Transform[2];
    [SerializeField] private Transform[] armFore = new Transform[2];
    [SerializeField] private Transform[] armFoot = new Transform[2];
    [SerializeField] private Transform[] armJackA = new Transform[2];
    [SerializeField] private Transform[] armRodA = new Transform[2];
    [SerializeField] private Transform[] armJackB = new Transform[2];
    [SerializeField] private Transform[] armRodB = new Transform[2];
    [SerializeField] private Transform[] hookPoints = new Transform[2];
    [SerializeField] private Transform[] hoods = new Transform[2];
    [SerializeField] private Transform[] talons = new Transform[8]; // 4 per bay
    [SerializeField] private Transform[] fingersL = new Transform[18]; // 9 per bay
    [SerializeField] private Transform[] fingersR = new Transform[18];
    [SerializeField] private Renderer[] guideGreen = new Renderer[2];
    [SerializeField] private Renderer[] guideAmber = new Renderer[2];
    [SerializeField] private Renderer[] guideRed = new Renderer[2];
    [SerializeField] private Transform[] fighterSlots = new Transform[2];

    // Stern drone bays (0 = L, 1 = R).
    [SerializeField] private Transform[] sternFlaps = new Transform[2];
    [SerializeField] private Transform[] reels = new Transform[2];
    [SerializeField] private Transform[] baskets = new Transform[2];
    [SerializeField] private Transform[] lineStarts = new Transform[2];
    [SerializeField] private Transform[] droneSlots = new Transform[2];

    // Inner-engine sleep hardware & fans.
    [SerializeField] private Transform[] shutters = new Transform[2];
    [SerializeField] private Transform[] lidUp = new Transform[2];
    [SerializeField] private Transform[] lidLow = new Transform[2];
    [SerializeField] private Transform[] fansIn = new Transform[2];
    [SerializeField] private Transform[] fansOut = new Transform[2];

    // Blown slats.
    [SerializeField] private Transform slatL, slatR, slatOutL, slatOutR;

    // Gear jacks.
    [SerializeField] private Transform jackN, jackRodN, jackL, jackRodL, jackR, jackRodR;

    // Defensive lasers (no guns).
    [SerializeField] private Transform laserVentral, muzzleVentral, laserDorsal, muzzleDorsal;

    // Nose landing light glare/beam (hidden whenever gear is retracted or folding).
    [SerializeField] private GameObject landingLightObj;
    private Renderer[] landingLightRenderers = Array.Empty<Renderer>();
    private Light[] landingLightBeams = Array.Empty<Light>();
    private bool landingLightVisible = true;

    // Runtime state (zero hot-loop allocations).
    private readonly Sb91BerthState[] berthStates = new Sb91BerthState[Sb91Domain.TotalBerthCount];
    private readonly Sb91FighterKind[] fighterKinds = { Sb91FighterKind.Fs12, Sb91FighterKind.Fs12 };
    private readonly float[] readyAt = new float[Sb91Domain.TotalBerthCount];
    private readonly float[] berthFuel01 = { 1f, 1f, 1f, 1f };
    private readonly Aircraft[] released = new Aircraft[Sb91Domain.TotalBerthCount];
    private readonly Transform[][] fighterVisuals = { new Transform[2], new Transform[2] }; // [bay][kind]
    private readonly Transform[] droneVisuals = new Transform[2];

    private readonly float[] doors01 = new float[2];
    private readonly float[] arm01 = new float[2];
    private readonly float[] claw01 = { 1f, 1f };
    private readonly float[] hood01 = new float[2];
    private readonly float[] aside01 = new float[2];
    private readonly float[] sternFlap01 = new float[2];
    private readonly float[] reel01 = new float[2];
    private readonly float[] launchDeadlines = new float[Sb91Domain.TotalBerthCount];

    private readonly Vector3[] fingerRestPosL = new Vector3[18];
    private readonly Vector3[] fingerRestPosR = new Vector3[18];
    private readonly Vector3[] fingerRestScaleL = new Vector3[18];
    private readonly Vector3[] fingerRestScaleR = new Vector3[18];
    private readonly Vector3[] hoodRestPos = new Vector3[2];
    private readonly Vector3[] hoodRestScale = new Vector3[2];
    private readonly Quaternion[] armTurnRest = new Quaternion[2];
    private readonly Quaternion[] armUpperRest = new Quaternion[2];
    private readonly Quaternion[] armForeRest = new Quaternion[2];
    private readonly Quaternion[] armFootRest = new Quaternion[2];
    private readonly Quaternion[] armJackARest = new Quaternion[2];
    private readonly Quaternion[] armRodARest = new Quaternion[2];
    private readonly Quaternion[] armJackBRest = new Quaternion[2];
    private readonly Quaternion[] armRodBRest = new Quaternion[2];
    private readonly Quaternion[] talonRest = new Quaternion[8];
    private readonly Quaternion[] sternFlapRest = new Quaternion[2];
    private readonly Quaternion[] reelRest = new Quaternion[2];
    private readonly Vector3[] basketRestPos = new Vector3[2];
    private readonly Vector3[] shutterRestScale = new Vector3[2];
    private readonly Quaternion[] lidUpRest = new Quaternion[2];
    private readonly Quaternion[] lidLowRest = new Quaternion[2];
    private Vector3 slatLRestPos, slatRRestPos, slatOutLRestPos, slatOutRRestPos;
    private Quaternion slatLRestRot, slatRRestRot, slatOutLRestRot, slatOutRRestRot;
    private Quaternion laserVentralRest, laserDorsalRest;
    private Quaternion jackNRest, jackRodNRest, jackLRest, jackRodLRest, jackRRest, jackRodRRest;

    private Turbofan[] engines = Array.Empty<Turbofan>();
    private float[] baseFuelMin = Array.Empty<float>();
    private float[] baseFuelMax = Array.Empty<float>();
    private float[] baseThrust = Array.Empty<float>();
    private SwingWingController swingController;
    private AeroPart rootPart;

    private readonly LineRenderer[] sternCables = new LineRenderer[2];
    private LineRenderer laserBeam;
    private Material beamMaterial;
    private Material cableMaterial;
    private MaterialPropertyBlock guideMpb;

    private readonly HashSet<int> blindedMissiles = new HashSet<int>();
    private readonly Dictionary<int, float> laseTimers = new Dictionary<int, float>(8);
    private Sb91LaserState laserState = new Sb91LaserState(1f, false, false, "LASER RDY");
    private bool laserEnabled = true;
    private int laserDefeatedCount;

    private bool autoSleepEnabled = true;
    private bool forceSleepOverride;
    private bool hasForceSleepOverride;
    private bool innerEnginesSleeping;
    private float shutters01;
    private float slats01;
    private float sweepFrac;
    private float forcedSweepFrac = -1f;
    private float appliedRcsDelta;
    private float liveRcs = Sb91Domain.RcsClean;
    private float appliedCarriedMassKg;
    private float deckSteadyTime;
    private bool launchBothPending;
    private int boardingSlot = -1;
    private int ownerFlyingSlot = -1;
    private float ownerCatchHoldTime;
    private int arrivingFighterSlot = -1;
    private bool testOverridePose;
    private float testDoorsTarget, testArmTarget, testHoodTarget, testFlapTarget, testReelTarget;

    // Public/internal telemetry for CockpitGlass, FlightDeckAnimator, ThrustFx, and SimHooks.
    internal Aircraft Owner => aircraft;
    internal float SweepFrac => sweepFrac;
    internal float SweepDeg => Sb91Domain.SweepDegFromFrac(sweepFrac);
    internal float Slats01 => slats01;
    internal float Shutters01 => shutters01;
    internal bool InnerEnginesSleeping => innerEnginesSleeping;
    internal float LiveRcs => liveRcs;
    internal bool LaserEnabled => laserEnabled;
    internal float LaserCharge01 => laserState.Charge01;
    internal bool LaserOverheated => laserState.Overheated;
    internal bool LaserLasing => laserState.Lasing;
    internal string LaserStatusLabel => laserState.StatusLabel;
    internal int LaserDefeatedCount => laserDefeatedCount;
    internal bool AnyArmOrLineOut => arm01[0] > 0.02f || arm01[1] > 0.02f || reel01[0] > 0.02f || reel01[1] > 0.02f;
    internal bool AnyBayOpen => doors01[0] > 0.02f || doors01[1] > 0.02f;
    internal bool AnySternOpen => sternFlap01[0] > 0.02f || sternFlap01[1] > 0.02f;
    internal float Doors01(int bay) => bay >= 0 && bay < 2 ? doors01[bay] : 0f;
    internal float Arm01(int bay) => bay >= 0 && bay < 2 ? arm01[bay] : 0f;
    internal float Hood01(int bay) => bay >= 0 && bay < 2 ? hood01[bay] : 0f;
    internal float SternFlap01(int side) => side >= 0 && side < 2 ? sternFlap01[side] : 0f;
    internal float Reel01(int side) => side >= 0 && side < 2 ? reel01[side] : 0f;
    internal Sb91BerthState BerthState(int slot) => slot >= 0 && slot < Sb91Domain.TotalBerthCount ? berthStates[slot] : Sb91BerthState.Empty;
    internal float BerthFuel01(int slot) => slot >= 0 && slot < Sb91Domain.TotalBerthCount ? berthFuel01[slot] : 0f;
    internal float BerthRearmRemainingS(int slot) => slot >= 0 && slot < Sb91Domain.TotalBerthCount ? Mathf.Max(0f, readyAt[slot] - Time.time) : 0f;
    internal Aircraft ReleasedAt(int slot) => slot >= 0 && slot < Sb91Domain.TotalBerthCount ? released[slot] : null;
    internal bool DeckReady => UnsafeDeckReason == null && deckSteadyTime >= DeckHoldSeconds;
    internal string DeckHoldReason => UnsafeDeckReason ?? (deckSteadyTime < DeckHoldSeconds ? "HOLD COURSE AND SPEED" : null);

    internal string DroneSummaryLabel
    {
        get
        {
            bool lReady = berthStates[2] == Sb91BerthState.Ready;
            bool rReady = berthStates[3] == Sb91BerthState.Ready;
            if (lReady && rReady) return "2 READY";
            if (lReady || rReady) return "1 READY";
            if (berthStates[2] == Sb91BerthState.Airborne || berthStates[3] == Sb91BerthState.Airborne) return "AIRBORNE";
            return "CYCLING";
        }
    }

    internal static string ShortLabel(Sb91BerthState state) => state switch
    {
        Sb91BerthState.Ready => "READY",
        Sb91BerthState.Servicing => "SERVICE",
        Sb91BerthState.Launching => "LAUNCH",
        Sb91BerthState.Airborne => "AWAY",
        Sb91BerthState.Recovering => "CATCH",
        Sb91BerthState.Stowing => "STOW",
        Sb91BerthState.Boarding => "BOARD",
        _ => "EMPTY",
    };

    private string UnsafeDeckReason
    {
        get
        {
            if (aircraft == null || aircraft.disabled || aircraft.rb == null || aircraft.NetworkHQ == null)
                return "BAY UNAVAILABLE";
            if (aircraft.gearState != LandingGear.GearState.LockedRetracted) return "RAISE LANDING GEAR";
            bool metric = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
            if (aircraft.radarAlt < Sb91Domain.MinBayRadarAltM)
                return metric ? "CLIMB ABOVE 200 M AGL" : "CLIMB ABOVE 660 FT AGL";
            Vector3 vel = aircraft.rb.linearVelocity;
            float fwd = Vector3.Dot(vel, transform.forward);
            if (!Sb91Domain.IsCatchSpeedSafe(fwd))
                return metric ? "HOLD 396 TO 684 KM/H" : "HOLD 214 TO 369 KT";
            bool steady = Mathf.Abs(vel.y) < 10f &&
                          Vector3.Angle(transform.up, Vector3.up) < 18f &&
                          aircraft.rb.angularVelocity.sqrMagnitude < 0.12f * 0.12f;
            return steady ? null : "HOLD COURSE AND SPEED";
        }
    }

    internal void Bind(Aircraft owner, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        if (nodes == null) return;
        Transform Get(string n) => nodes.TryGetValue(n, out Transform t) ? t : null;
        Renderer GetR(string n) => Get(n) is Transform t && t != null ? t.GetComponent<Renderer>() : null;

        string[] bays = { "F", "A" };
        for (int b = 0; b < 2; b++)
        {
            string k = bays[b];
            armTurn[b] = Get("Arm_" + k + "_Turn");
            armUpper[b] = Get("Arm_" + k + "_Upper");
            armFore[b] = Get("Arm_" + k + "_Fore");
            armFoot[b] = Get("Arm_" + k + "_Foot");
            armJackA[b] = Get("Arm_" + k + "_JackA");
            armRodA[b] = Get("Arm_" + k + "_RodA");
            armJackB[b] = Get("Arm_" + k + "_JackB");
            armRodB[b] = Get("Arm_" + k + "_RodB");
            hookPoints[b] = Get("HookPoint_" + k);
            hoods[b] = Get("Hood_" + k);
            fighterSlots[b] = Get("FighterSlot_" + k);
            guideGreen[b] = GetR("Guide_" + k + "_Green");
            guideAmber[b] = GetR("Guide_" + k + "_Amber");
            guideRed[b] = GetR("Guide_" + k + "_Red");

            for (int t = 0; t < 4; t++)
                talons[b * 4 + t] = Get("Arm_" + k + "_Talon_" + (t + 1));
            for (int f = 0; f < Sb91Domain.FingerCount; f++)
            {
                fingersL[b * Sb91Domain.FingerCount + f] = Get("Finger_" + k + (f + 1) + "_L");
                fingersR[b * Sb91Domain.FingerCount + f] = Get("Finger_" + k + (f + 1) + "_R");
            }
        }

        string[] sides = { "L", "R" };
        for (int s = 0; s < 2; s++)
        {
            string k = sides[s];
            sternFlaps[s] = Get("Stern_Flap_" + k);
            reels[s] = Get("Reel_" + k);
            baskets[s] = Get("Basket_" + k);
            lineStarts[s] = Get("LineStart_" + k);
            droneSlots[s] = Get("DroneSlot_" + k);

            shutters[s] = Get("Shutter_" + k);
            lidUp[s] = Get("Lid_Up_" + k);
            lidLow[s] = Get("Lid_Low_" + k);
            fansIn[s] = Get("Fan_In_" + k);
            fansOut[s] = Get("Fan_Out_" + k);
        }

        slatL = Get("Slat_L");
        slatR = Get("Slat_R");
        slatOutL = Get("Slat_Out_L");
        slatOutR = Get("Slat_Out_R");

        jackN = Get("Jack_N");
        jackRodN = Get("JackRod_N");
        jackL = Get("Jack_L");
        jackRodL = Get("JackRod_L");
        jackR = Get("Jack_R");
        jackRodR = Get("JackRod_R");

        laserVentral = Get("Laser_N");
        muzzleVentral = Get("Muzzle_Laser_N");
        laserDorsal = Get("Laser_B");
        muzzleDorsal = Get("Muzzle_Laser_B");
    }

    internal void BindLandingLight(GameObject light) => landingLightObj = light;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        rootPart = GetComponent<AeroPart>();
        swingController = GetComponent<SwingWingController>();
        guideMpb = new MaterialPropertyBlock();

        CacheRestPoses();
        CacheEngines();
        CacheParasiteVisuals();
        if (landingLightObj != null)
        {
            landingLightRenderers = landingLightObj.GetComponentsInChildren<Renderer>(true);
            landingLightBeams = landingLightObj.GetComponentsInChildren<Light>(true);
        }
        BuildLineRenderers();

        // Start with full carrier complement ready aboard (2 fighters + 2 stern drones).
        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
        {
            berthStates[i] = Sb91BerthState.Ready;
            berthFuel01[i] = 1f;
            readyAt[i] = 0f;
        }
        RefreshParasiteVisuals();
    }

    private void OnDisable()
    {
        ResetRcsDelta();
        ResetCarriedMass();
        if (laserBeam != null) laserBeam.enabled = false;
        for (int i = 0; i < 2; i++)
            if (sternCables[i] != null) sternCables[i].enabled = false;
        blindedMissiles.Clear();
        laseTimers.Clear();
    }

    private void OnDestroy()
    {
        ResetRcsDelta();
        ResetCarriedMass();
        for (int i = 0; i < released.Length; i++)
            if (released[i] != null && released[i].TryGetComponent(out Sb91ParasiteCapture cap))
                cap.Cancel();
        if (beamMaterial != null) { Destroy(beamMaterial); beamMaterial = null; }
        if (cableMaterial != null) { Destroy(cableMaterial); cableMaterial = null; }
        if (laserBeam != null) { Destroy(laserBeam.gameObject); laserBeam = null; }
        for (int i = 0; i < 2; i++)
            if (sternCables[i] != null) { Destroy(sternCables[i].gameObject); sternCables[i] = null; }
    }

    // ---- ICarrierBay contract ----

    public bool TryReadBay(out CarrierBayStatus status)
    {
        int readyFighters = 0;
        bool approaching = false, cycling = false, anyAirborne = false, recallable = false;
        var sb = new StringBuilder(64);
        string[] names = { "FWD", "AFT", "DRN L", "DRN R" };

        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
        {
            Sb91BerthState st = berthStates[i];
            if (st == Sb91BerthState.Ready) readyFighters++;
            approaching |= st == Sb91BerthState.Recovering;
            cycling |= st == Sb91BerthState.Launching || st == Sb91BerthState.Stowing || st == Sb91BerthState.Boarding;
            anyAirborne |= st == Sb91BerthState.Airborne;
            recallable |= CanRecallSlot(i);
            if (sb.Length > 0) sb.Append(" / ");
            sb.Append(names[i]).Append(' ').Append(ShortLabel(st));
        }

        string launchBlocked = cycling || approaching ? "BAY CYCLE IN PROGRESS" : DeckHoldReason;
        bool hasTarget = MegaplaneBayControls.HasHostileTarget(aircraft);

        status = new CarrierBayStatus
        {
            Slots = sb.ToString(),
            LaunchBlocked = readyFighters > 0 ? launchBlocked : "NO SERVICED CRAFT",
            LaunchBothBlocked = readyFighters > 1 ? launchBlocked : readyFighters > 0 ? "ONLY ONE CRAFT READY" : "NO SERVICED CRAFT",
            RecallBlocked = cycling ? "BAY CYCLE IN PROGRESS" : !anyAirborne ? "NO CRAFT TO RECALL" : !recallable ? "CRAFT OUT OF REACH" : null,
            WaveOffBlocked = approaching ? null : "NO ACTIVE APPROACH",
            TaskBlocked = !anyAirborne ? "NO AIRBORNE CRAFT" : !hasTarget ? "NO HOSTILE TARGET" : null,
        };
        return true;
    }

    public void RequestBay(CarrierBayAction action)
    {
        if (aircraft == null || aircraft.disabled) return;
        TryReadBay(out CarrierBayStatus st);
        string blocked = action switch
        {
            CarrierBayAction.Launch => st.LaunchBlocked,
            CarrierBayAction.LaunchBoth => st.LaunchBothBlocked,
            CarrierBayAction.Recall => st.RecallBlocked,
            CarrierBayAction.TaskTargets => st.TaskBlocked,
            _ => st.WaveOffBlocked,
        };
        if (blocked != null)
        {
            HudBus.Notice("sys", HudTone.Caution, blocked);
            return;
        }

        switch (action)
        {
            case CarrierBayAction.Launch:
                if (LaunchNextReady()) HudBus.Notice("sys", HudTone.Ready, "SB-91: LAUNCHING PARASITE");
                break;
            case CarrierBayAction.LaunchBoth:
                if (LaunchBoth()) HudBus.Notice("sys", HudTone.Ready, "SB-91: SCRAMBLING COMPLEMENT");
                break;
            case CarrierBayAction.Recall:
                if (RecallAll() > 0) HudBus.Notice("sys", HudTone.Info, "SB-91: RECALLING CRAFT");
                break;
            case CarrierBayAction.WaveOff:
                if (WaveOffAll() > 0) HudBus.Notice("sys", HudTone.Info, "SB-91: WAVE OFF");
                break;
            case CarrierBayAction.TaskTargets:
                if (TaskAirborneToTargets() > 0) HudBus.Notice("sys", HudTone.Info, "SB-91: CRAFT TASKED");
                break;
        }
    }

    public int OpenDockSlots()
    {
        if (aircraft == null || !aircraft.IsServer || aircraft.disabled || aircraft.rb == null) return 0;
        int open = 0;
        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
            if (berthStates[i] == Sb91BerthState.Airborne || berthStates[i] == Sb91BerthState.Empty) open++;
        return open;
    }

    public bool CanDockAircraft(Aircraft craft) => FindDockSlot(craft) >= 0;

    public bool DockAircraft(Aircraft craft)
    {
        int slot = FindDockSlot(craft);
        if (slot < 0) return false;
        if (slot < Sb91Domain.FighterBayCount)
            fighterKinds[slot] = KindFromKey(craft.definition.jsonKey);
        released[slot] = craft;
        berthStates[slot] = Sb91BerthState.Recovering;
        if (craft.Player == null)
            craft.gameObject.AddComponent<Sb91ParasiteCapture>().Begin(this, slot, departing: false);
        return true;
    }

    // ---- Direct controls & probe commands ----

    internal void SetTestOverridePose(bool active, float doors = 0f, float arm = 0f, float hood = 0f, float flap = 0f, float reel = 0f)
    {
        testOverridePose = active;
        testDoorsTarget = Mathf.Clamp01(doors);
        testArmTarget = Mathf.Clamp01(arm);
        testHoodTarget = Mathf.Clamp01(hood);
        testFlapTarget = Mathf.Clamp01(flap);
        testReelTarget = Mathf.Clamp01(reel);
    }

    internal void ForceSweep(float frac)
    {
        forcedSweepFrac = frac < 0f ? -1f : Mathf.Clamp01(frac);
        if (swingController != null && Sb91SwingRefs.SwingModeRef != null)
            Sb91SwingRefs.SwingModeRef(swingController) = forcedSweepFrac >= 0f
                ? SwingWingController.SwingWingMode.Manual
                : SwingWingController.SwingWingMode.Auto;
        if (forcedSweepFrac >= 0f && aircraft != null)
        {
            ControlInputs inp = aircraft.GetInputs();
            if (inp != null) inp.customAxis1 = Sb91Domain.ComputeAllowedSweepFrac(forcedSweepFrac, AnyArmOrLineOut);
        }
    }

    internal void SetInnerEnginesSleepOverride(bool? sleep)
    {
        hasForceSleepOverride = sleep.HasValue;
        forceSleepOverride = sleep ?? false;
    }

    internal void ToggleLaser(bool announce = true)
    {
        laserEnabled = !laserEnabled;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            HudBus.Notice("sys", HudTone.Info, laserEnabled ? "SB-91 DEFENSIVE LASERS: ACTIVE" : "SB-91 DEFENSIVE LASERS: STANDBY");
    }

    internal bool RequestBoardFighter(int baySlot)
    {
        if (aircraft == null || aircraft.disabled || !aircraft.IsServer) return false;
        if (baySlot < 0 || baySlot >= Sb91Domain.FighterBayCount) return false;
        if (berthStates[baySlot] != Sb91BerthState.Ready || !DeckReady) return false;
        boardingSlot = baySlot;
        berthStates[baySlot] = Sb91BerthState.Boarding;
        launchDeadlines[baySlot] = Time.time + LaunchTimeoutSeconds;
        HudBus.Notice("sys", HudTone.Ready, "SB-91: BOARDING FIGHTER — DROPPING HOOD");
        return true;
    }

    internal bool LaunchSlot(int slot)
    {
        if (aircraft == null || !aircraft.IsServer || aircraft.disabled || !DeckReady) return false;
        if (slot < 0 || slot >= Sb91Domain.TotalBerthCount || berthStates[slot] != Sb91BerthState.Ready) return false;
        berthStates[slot] = Sb91BerthState.Launching;
        launchDeadlines[slot] = Time.time + LaunchTimeoutSeconds;
        return true;
    }

    internal bool LaunchNextReady()
    {
        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
            if (berthStates[i] == Sb91BerthState.Ready) return LaunchSlot(i);
        return false;
    }

    internal bool LaunchBoth()
    {
        if (!LaunchNextReady()) return false;
        launchBothPending = true;
        return true;
    }

    internal int RecallAll()
    {
        launchBothPending = false;
        int n = 0;
        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
        {
            if (!CanRecallSlot(i)) continue;
            berthStates[i] = Sb91BerthState.Recovering;
            if (released[i].Player == null && !released[i].TryGetComponent(out Sb91ParasiteCapture _))
                released[i].gameObject.AddComponent<Sb91ParasiteCapture>().Begin(this, i, departing: false);
            n++;
        }
        return n;
    }

    internal int WaveOffAll()
    {
        launchBothPending = false;
        int n = 0;
        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
        {
            if (berthStates[i] != Sb91BerthState.Recovering) continue;
            if (released[i] != null && released[i].TryGetComponent(out Sb91ParasiteCapture cap)) cap.WaveOff();
            else berthStates[i] = Sb91BerthState.Airborne;
            n++;
        }
        return n;
    }

    internal int TaskAirborneToTargets()
    {
        if (aircraft == null || !aircraft.IsServer || aircraft.disabled || aircraft.weaponManager == null) return 0;
        List<Unit> targets = aircraft.weaponManager.GetTargetList();
        if (targets == null || targets.Count == 0) return 0;
        int count = 0;
        for (int i = 0; i < released.Length; i++)
        {
            Aircraft craft = released[i];
            if (craft == null || craft.disabled || craft.NetworkHQ != aircraft.NetworkHQ) continue;
            if (MegaplaneBay.AssignHostileTargets(craft, targets, aircraft.NetworkHQ) > 0) count++;
        }
        return count;
    }

    internal bool TryGetCatchOffset(out float dx, out float dy, out float dz)
    {
        dx = dy = dz = 0f;
        for (int i = 0; i < Sb91Domain.FighterBayCount; i++)
        {
            if (berthStates[i] != Sb91BerthState.Recovering && i != ownerFlyingSlot) continue;
            Aircraft craft = released[i];
            if (craft == null || craft.disabled || hookPoints[i] == null) continue;
            Vector3 local = transform.InverseTransformDirection(craft.transform.position - hookPoints[i].position);
            dx = local.x;
            dy = local.y;
            dz = local.z;
            return true;
        }
        return false;
    }

    internal Vector3 HookWorldPosition(int slot)
    {
        if (slot < Sb91Domain.FighterBayCount && hookPoints[slot] != null) return hookPoints[slot].position;
        int side = slot - Sb91Domain.FighterBayCount;
        if (side >= 0 && side < 2 && baskets[side] != null) return baskets[side].position;
        return transform.position - transform.up * 6f;
    }

    internal bool CanEnterCatch(int slot)
    {
        if (!DeckReady) return false;
        if (slot < Sb91Domain.FighterBayCount)
        {
            if (doors01[slot] < 0.95f || arm01[slot] < 0.95f) return false;
            if (arrivingFighterSlot < 0) arrivingFighterSlot = slot;
            return arrivingFighterSlot == slot;
        }
        int side = slot - Sb91Domain.FighterBayCount;
        return side >= 0 && side < 2 && sternFlap01[side] > 0.95f && reel01[side] > 0.90f;
    }

    internal void ClearApproach(int slot)
    {
        if (arrivingFighterSlot == slot) arrivingFighterSlot = -1;
    }

    internal void CancelCapture(int slot)
    {
        if (slot < 0 || slot >= Sb91Domain.TotalBerthCount) return;
        ClearApproach(slot);
        if (berthStates[slot] == Sb91BerthState.Recovering)
            berthStates[slot] = released[slot] != null && !released[slot].disabled ? Sb91BerthState.Airborne : Sb91BerthState.Empty;
    }

    internal bool LatchCraft(int slot, Aircraft craft)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (aircraft == null || !aircraft.IsServer || craft == null || released[slot] != craft || spawner == null || !spawner.IsServer)
            return false;
        berthStates[slot] = Sb91BerthState.Stowing;
        berthFuel01[slot] = craft.GetFuelLevel();
        released[slot] = null;
        if (ownerFlyingSlot == slot)
        {
            ownerFlyingSlot = -1;
            ownerCatchHoldTime = 0f;
            if (UnitControlState.IsPossessing) UnitControlState.ReleaseControl("DOCKED TO SB-91");
            UnitControlState.HoldHomeAircraft(false);
        }
        spawner.ServerObjectManager.Destroy(craft.gameObject);
        return true;
    }

    // ---- Main loops ----

    private void FixedUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.fixedDeltaTime;
        bool powered = !aircraft.disabled && aircraft.Ignition;

        UpdateSweepInterlock();
        UpdateInnerEngineSleep(powered, dt);
        UpdateRcsAndCarriedMass();
        UpdateOwnerReturnCatch(dt);

        // Point-defense IR lasers (NO guns).
        float threatDist = Sb91Domain.LaserRangeM;
        Missile irThreat = powered && laserEnabled
            ? IrThreats.Nearest(aircraft, transform.position, Sb91Domain.LaserRangeM, blindedMissiles, out threatDist)
            : null;
        laserState = Sb91Domain.StepDefenseLaser(laserState.Charge01, laserState.Overheated, laserEnabled, irThreat != null, powered, dt);
        UpdateDefenseLasers(irThreat, threatDist, dt);
    }

    private void Update()
    {
        if (aircraft == null) return;
        float dt = Time.deltaTime;
        deckSteadyTime = UnsafeDeckReason == null ? Mathf.Min(DeckHoldSeconds, deckSteadyTime + dt) : 0f;

        if (aircraft.IsServer)
            StepCarrierStateMachine(dt);

        StepMechanisms(dt);
        StepSlatsAndFans(dt);
    }

    private void LateUpdate()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        UpdateLandingLight();
        UpdateGearJacks();
        UpdateSternCables();
    }

    private void UpdateLandingLight()
    {
        if (landingLightObj == null) return;
        bool show = !aircraft.disabled && aircraft.gearState == LandingGear.GearState.LockedExtended;
        if (show == landingLightVisible && (show || !landingLightObj.activeSelf)) return;
        landingLightVisible = show;
        for (int i = 0; i < landingLightRenderers.Length; i++)
            if (landingLightRenderers[i] != null) landingLightRenderers[i].forceRenderingOff = !show;
        for (int i = 0; i < landingLightBeams.Length; i++)
            if (landingLightBeams[i] != null) landingLightBeams[i].enabled = show;
        if (!show && landingLightObj.activeSelf) landingLightObj.SetActive(false);
    }

    // ---- Carrier state machine ----

    private void StepCarrierStateMachine(float dt)
    {
        if (aircraft.disabled)
        {
            launchBothPending = false;
            for (int i = 0; i < released.Length; i++)
                if (released[i] != null && released[i].TryGetComponent(out Sb91ParasiteCapture cap)) cap.Cancel();
            return;
        }

        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
        {
            if (berthStates[i] == Sb91BerthState.Servicing)
            {
                float progress = 1f - Mathf.Clamp01((readyAt[i] - Time.time) / Sb91Domain.RearmSeconds);
                berthFuel01[i] = Mathf.Max(berthFuel01[i], progress);
                if (Time.time >= readyAt[i])
                {
                    berthFuel01[i] = 1f;
                    berthStates[i] = Sb91BerthState.Ready;
                }
            }
            else if (berthStates[i] == Sb91BerthState.Recovering && (released[i] == null || released[i].disabled))
            {
                CancelCapture(i);
            }
            else if ((berthStates[i] == Sb91BerthState.Launching || berthStates[i] == Sb91BerthState.Boarding) && Time.time > launchDeadlines[i])
            {
                berthStates[i] = Sb91BerthState.Ready;
                if (boardingSlot == i) boardingSlot = -1;
            }
            else if (berthStates[i] == Sb91BerthState.Airborne && (released[i] == null || released[i].disabled))
            {
                released[i] = null;
                berthStates[i] = Sb91BerthState.Empty;
                if (ownerFlyingSlot == i) { ownerFlyingSlot = -1; UnitControlState.HoldHomeAircraft(false); }
            }
        }

        // Belly fighter launch / boarding / stow triggers.
        for (int b = 0; b < Sb91Domain.FighterBayCount; b++)
        {
            if (berthStates[b] == Sb91BerthState.Boarding && hood01[b] >= 0.98f && aside01[b] >= 0.98f)
            {
                // Boarding complete: pull hood up, then launch fighter and hand player into it!
                berthStates[b] = Sb91BerthState.Launching;
                launchDeadlines[b] = Time.time + LaunchTimeoutSeconds;
            }
            else if (berthStates[b] == Sb91BerthState.Launching && doors01[b] >= 0.98f && arm01[b] >= 0.98f && claw01[b] <= 0.05f && DeckReady)
            {
                bool isOwnerBoard = boardingSlot == b;
                boardingSlot = -1;
                ReleaseCraft(b, boardOwner: isOwnerBoard);
            }
            else if (berthStates[b] == Sb91BerthState.Stowing && arm01[b] <= 0.02f && doors01[b] <= 0.02f)
            {
                ClearApproach(b);
                readyAt[b] = Time.time + Sb91Domain.RearmSeconds;
                berthStates[b] = Sb91BerthState.Servicing;
            }
        }

        // Stern drone launch / stow triggers.
        for (int s = 0; s < Sb91Domain.DroneBayCount; s++)
        {
            int slot = Sb91Domain.FighterBayCount + s;
            if (berthStates[slot] == Sb91BerthState.Launching && sternFlap01[s] >= 0.98f && reel01[s] >= 0.30f && DeckReady)
            {
                ReleaseCraft(slot, boardOwner: false);
            }
            else if (berthStates[slot] == Sb91BerthState.Stowing && reel01[s] <= 0.02f && sternFlap01[s] <= 0.02f)
            {
                readyAt[slot] = Time.time + Sb91Domain.RearmSeconds * 0.6f;
                berthStates[slot] = Sb91BerthState.Servicing;
            }
        }

        if (launchBothPending && DeckReady)
        {
            bool anyBusy = false;
            for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
                if (berthStates[i] == Sb91BerthState.Launching) { anyBusy = true; break; }
            if (!anyBusy)
            {
                if (!LaunchNextReady()) launchBothPending = false;
            }
        }
    }

    private void ReleaseCraft(int slot, bool boardOwner)
    {
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        string key = slot < Sb91Domain.FighterBayCount
            ? (fighterKinds[slot] == Sb91FighterKind.Fs20 ? "SmallFighter1" : "Fighter1")
            : Sb91Domain.DroneKey;
        if (spawner == null || !spawner.IsServer ||
            !(Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition unit) && unit is AircraftDefinition def))
        {
            berthStates[slot] = Sb91BerthState.Ready;
            return;
        }

        Vector3 pos = HookWorldPosition(slot) - transform.up * (slot < Sb91Domain.FighterBayCount ? 1.8f : 0.8f);
        Quaternion rot = transform.rotation;
        Vector3 vel = aircraft.rb != null ? aircraft.rb.linearVelocity - transform.up * 5.5f : transform.forward * 140f;

        Loadout loadout = def.aircraftParameters != null && def.aircraftParameters.StandardLoadouts != null && def.aircraftParameters.StandardLoadouts.Length > 0
            ? def.aircraftParameters.StandardLoadouts[0].loadout
            : new Loadout();
        LiveryKey livery = default;
        if (def.aircraftParameters != null && aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null)
        {
            try
            {
                var list = new List<(LiveryKey key, string name)>();
                LoadoutSelector.GetLiveryOptions(list, def, aircraft.NetworkHQ.faction.factionName, true);
                if (list.Count > 0) livery = list[0].key;
            }
            catch (Exception ex) { ModLog.WarnOnce("Sb91.SelectLivery", ex); }
        }

        Aircraft craft = spawner.SpawnAircraft(
            null, def.unitPrefab, loadout, 1f, livery, pos.ToGlobalPosition(), rot, vel,
            null, aircraft.NetworkHQ, null, 0.85f, 0.85f);
        if (craft == null)
        {
            berthStates[slot] = Sb91BerthState.Ready;
            return;
        }

        try
        {
            craft.SetGear(LandingGear.GearState.LockedRetracted);
            if (!craft.Ignition) craft.CmdToggleIgnition();
        }
        catch (Exception ex) { ModLog.WarnOnce("Sb91.CraftLaunchSetup", ex); }

        released[slot] = craft;
        berthStates[slot] = Sb91BerthState.Airborne;
        RefreshParasiteVisuals();

        if (boardOwner && GameManager.IsLocalAircraft(aircraft) && UnitControlState.Available)
        {
            ownerFlyingSlot = slot;
            ownerCatchHoldTime = 0f;
            UnitControlState.HoldHomeAircraft(true);
            UnitControlState.RequestPossess(craft);
            HudBus.Notice("sys", HudTone.Ready, "BOARDED PARASITE FIGHTER — FLY UNDER HOOK TO RE-DOCK");
        }
        else
        {
            craft.gameObject.AddComponent<Sb91ParasiteCapture>().Begin(this, slot, departing: true);
        }
    }

    private void UpdateOwnerReturnCatch(float dt)
    {
        if (ownerFlyingSlot < 0 || ownerFlyingSlot >= Sb91Domain.FighterBayCount) return;
        Aircraft fighter = released[ownerFlyingSlot];
        if (fighter == null || fighter.disabled || hookPoints[ownerFlyingSlot] == null)
        {
            ownerFlyingSlot = -1;
            ownerCatchHoldTime = 0f;
            return;
        }

        // Open arm automatically when owner fighter flies within 120 m below Needletail.
        Vector3 deltaWorld = fighter.transform.position - hookPoints[ownerFlyingSlot].position;
        if (deltaWorld.sqrMagnitude < 120f * 120f && berthStates[ownerFlyingSlot] == Sb91BerthState.Airborne)
            berthStates[ownerFlyingSlot] = Sb91BerthState.Recovering;

        if (berthStates[ownerFlyingSlot] != Sb91BerthState.Recovering || arm01[ownerFlyingSlot] < 0.90f) return;

        Vector3 local = transform.InverseTransformDirection(deltaWorld);
        float relSpeed = aircraft.rb != null && fighter.rb != null
            ? (fighter.rb.linearVelocity - aircraft.rb.linearVelocity).magnitude
            : 0f;

        if (Sb91Domain.IsInsideCatchBox(local.x, local.y, local.z, relSpeed))
        {
            ownerCatchHoldTime += dt;
            if (ownerCatchHoldTime >= Sb91Domain.CatchHoldSeconds)
                LatchCraft(ownerFlyingSlot, fighter);
        }
        else
        {
            ownerCatchHoldTime = Mathf.Max(0f, ownerCatchHoldTime - dt * 2f);
        }
    }

    // ---- Articulated mechanisms (matching sb91_pose.py & sb91_moves.py) ----

    private void StepMechanisms(float dt)
    {
        // Belly bays: doors/fingers, 2-link IK arm, talons, boarding hood, guide lamps.
        for (int b = 0; b < Sb91Domain.FighterBayCount; b++)
        {
            Sb91BerthState st = berthStates[b];
            bool hasFighterInside = st == Sb91BerthState.Ready || st == Sb91BerthState.Servicing ||
                                    st == Sb91BerthState.Stowing || st == Sb91BerthState.Boarding;

            float wantDoors, wantArm, wantClaw, wantHood, wantAside;
            if (testOverridePose)
            {
                wantDoors = testDoorsTarget;
                wantArm = testArmTarget;
                wantHood = testHoodTarget;
                wantAside = testHoodTarget;
                wantClaw = hasFighterInside ? 1f : 0f;
            }
            else if (st == Sb91BerthState.Boarding)
            {
                wantDoors = 0f;
                wantArm = 0f;
                wantClaw = 1f;
                wantAside = 1f;
                wantHood = aside01[b] > 0.85f ? 1f : 0f;
            }
            else if (st == Sb91BerthState.Launching)
            {
                wantHood = 0f;
                wantAside = 0f;
                bool hoodClear = hood01[b] <= 0.05f && aside01[b] <= 0.05f;
                wantDoors = hoodClear ? 1f : 0f;
                wantArm = doors01[b] > 0.90f ? 1f : 0f;
                wantClaw = arm01[b] >= 0.96f ? 0f : 1f;
            }
            else if (st == Sb91BerthState.Recovering)
            {
                wantHood = 0f;
                wantAside = 0f;
                wantDoors = 1f;
                wantArm = doors01[b] > 0.90f ? 1f : 0f;
                wantClaw = 0f;
            }
            else if (st == Sb91BerthState.Stowing)
            {
                wantHood = 0f;
                wantAside = 0f;
                wantClaw = 1f;
                wantArm = claw01[b] > 0.85f ? 0f : arm01[b];
                wantDoors = arm01[b] <= 0.05f ? 0f : 1f;
            }
            else
            {
                wantHood = 0f;
                wantAside = 0f;
                wantArm = 0f;
                wantDoors = 0f;
                wantClaw = hasFighterInside ? 1f : 0f;
            }

            hood01[b] = Mathf.MoveTowards(hood01[b], wantHood, dt / Sb91Domain.HoodDurationS);
            aside01[b] = Mathf.MoveTowards(aside01[b], wantAside, dt / 2.5f);
            doors01[b] = Mathf.MoveTowards(doors01[b], wantDoors, dt / Sb91Domain.DoorsDurationS);
            arm01[b] = Mathf.MoveTowards(arm01[b], wantArm, dt / Sb91Domain.ArmDurationS);
            claw01[b] = Mathf.MoveTowards(claw01[b], wantClaw, dt / Sb91Domain.ClawDurationS);

            ApplyFingersPose(b, hasFighterInside ? fighterKinds[b] : (Sb91FighterKind?)null);
            ApplyArmPose(b, fighterKinds[b]);
            ApplyHoodPose(b, fighterKinds[b]);
            ApplyGuideLamps(b, st);
        }

        // Stern drone bays: flaps, reels, baskets.
        for (int s = 0; s < Sb91Domain.DroneBayCount; s++)
        {
            Sb91BerthState st = berthStates[Sb91Domain.FighterBayCount + s];
            float wantFlap, wantReel;
            if (testOverridePose)
            {
                wantFlap = testFlapTarget;
                wantReel = testReelTarget;
            }
            else if (st == Sb91BerthState.Launching)
            {
                wantFlap = 1f;
                wantReel = sternFlap01[s] > 0.90f ? 0.35f : 0f;
            }
            else if (st == Sb91BerthState.Recovering)
            {
                wantFlap = 1f;
                wantReel = sternFlap01[s] > 0.90f ? 1f : 0f;
            }
            else
            {
                wantReel = 0f;
                wantFlap = reel01[s] <= 0.04f ? 0f : 1f;
            }

            sternFlap01[s] = Mathf.MoveTowards(sternFlap01[s], wantFlap, dt / Sb91Domain.SternFlapDurationS);
            reel01[s] = Mathf.MoveTowards(reel01[s], wantReel, dt / Sb91Domain.SternReelDurationS);

            if (sternFlaps[s] != null)
                sternFlaps[s].localRotation = sternFlapRest[s] * Quaternion.AngleAxis(-Sb91Domain.SternFlapTurnDeg * sternFlap01[s], Vector3.right);
            if (reels[s] != null)
                reels[s].localRotation = reelRest[s] * Quaternion.AngleAxis(-Sb91Domain.SternReelTurnsDeg * reel01[s], Vector3.right);
            if (baskets[s] != null)
            {
                Sb91Domain.SternBasketOffsetGen(reel01[s], out float dxGen, out float dzGen);
                // Generator (dx_aft, 0, dz_up) -> Unity (0, +dzGen, -dxGen).
                baskets[s].localPosition = basketRestPos[s] + new Vector3(0f, dzGen, -dxGen);
            }
        }

        // Inner-engine sleep shutters & nozzle eyelids.
        float wantShutters = innerEnginesSleeping ? 1f : 0f;
        shutters01 = Mathf.MoveTowards(shutters01, wantShutters, dt / Sb91Domain.ShuttersDurationS);
        float shutterScaleX = Sb91Domain.ShutterScaleX(shutters01);
        for (int s = 0; s < 2; s++)
        {
            if (shutters[s] != null)
            {
                Vector3 rs = shutterRestScale[s];
                shutters[s].localScale = new Vector3(rs.x * shutterScaleX, rs.y, rs.z);
            }
            if (lidUp[s] != null)
                lidUp[s].localRotation = lidUpRest[s] * Quaternion.AngleAxis(-Sb91Domain.LidCloseDeg * shutters01, Vector3.right);
            if (lidLow[s] != null)
                lidLow[s].localRotation = lidLowRest[s] * Quaternion.AngleAxis(+Sb91Domain.LidCloseDeg * shutters01, Vector3.right);
        }

        RefreshParasiteVisuals();
    }

    private void ApplyFingersPose(int bay, Sb91FighterKind? aboardKind)
    {
        for (int i = 0; i < Sb91Domain.FingerCount; i++)
        {
            Sb91Domain.FingerPlacement(bay, i, doors01[bay], aboardKind, out float scaleX, out float shiftOut, out float liftY);
            int idx = bay * Sb91Domain.FingerCount + i;
            if (fingersR[idx] != null)
            {
                Vector3 rs = fingerRestScaleR[idx];
                fingersR[idx].localScale = new Vector3(rs.x * scaleX, rs.y, rs.z);
                fingersR[idx].localPosition = fingerRestPosR[idx] + new Vector3(+shiftOut, liftY, 0f);
            }
            if (fingersL[idx] != null)
            {
                Vector3 rs = fingerRestScaleL[idx];
                fingersL[idx].localScale = new Vector3(rs.x * scaleX, rs.y, rs.z);
                fingersL[idx].localPosition = fingerRestPosL[idx] + new Vector3(-shiftOut, liftY, 0f);
            }
        }
    }

    private void ApplyArmPose(int bay, Sb91FighterKind kind)
    {
        if (armUpper[bay] == null || armFore[bay] == null) return;

        float bayX = bay == 0 ? Sb91Domain.BayFrontX : Sb91Domain.BayRearX;
        float shX = bayX + Sb91Domain.ShoulderBayX;
        float shZ = Sb91Domain.ShoulderZ;

        Sb91Domain.ArmWristGen(bay, 0f, Sb91FighterKind.Fs12, out float w0x, out float w0z);
        Sb91Domain.ArmWristGen(bay, arm01[bay], kind, out float w1x, out float w1z);
        Sb91Domain.ArmElbowGen(shX, shZ, w0x, w0z, out float e0x, out float e0z);
        Sb91Domain.ArmElbowGen(shX, shZ, w1x, w1z, out float e1x, out float e1z);

        // Aside swing around vertical Y axis during boarding (+20 deg in Unity LH = -20 deg RH around +Z_gen).
        Quaternion qTurn = Quaternion.AngleAxis(+Sb91Domain.ArmAsideDeg * aside01[bay], Vector3.up);
        if (armTurn[bay] != null) armTurn[bay].localRotation = armTurnRest[bay] * qTurn;

        Quaternion qUpper = AimFromGen(shX, shZ, e0x, e0z, shX, shZ, e1x, e1z);
        Quaternion qFore = AimFromGen(e0x, e0z, w0x, w0z, e1x, e1z, w1x, w1z);

        armUpper[bay].localRotation = qUpper * armUpperRest[bay];
        armFore[bay].localRotation = Quaternion.Inverse(qUpper) * qFore * armForeRest[bay];
        if (armFoot[bay] != null)
            armFoot[bay].localRotation = Quaternion.Inverse(qFore) * Quaternion.Inverse(qTurn) * armFootRest[bay];

        Sb91Domain.ArmJacksGen(shX, shZ, e0x, e0z, w0x, w0z,
            out float a0x0, out float a0z0, out float a1x0, out float a1z0,
            out float b0x0, out float b0z0, out float b1x0, out float b1z0);
        Sb91Domain.ArmJacksGen(shX, shZ, e1x, e1z, w1x, w1z,
            out float a0x1, out float a0z1, out float a1x1, out float a1z1,
            out float b0x1, out float b0z1, out float b1x1, out float b1z1);

        Quaternion qJackA = AimFromGen(a0x0, a0z0, a1x0, a1z0, a0x1, a0z1, a1x1, a1z1);
        Quaternion qJackB = AimFromGen(b0x0, b0z0, b1x0, b1z0, b0x1, b0z1, b1x1, b1z1);
        if (armJackA[bay] != null) armJackA[bay].localRotation = qJackA * armJackARest[bay];
        if (armRodA[bay] != null) armRodA[bay].localRotation = Quaternion.Inverse(qUpper) * qJackA * armRodARest[bay];
        if (armJackB[bay] != null) armJackB[bay].localRotation = Quaternion.Inverse(qUpper) * qJackB * armJackBRest[bay];
        if (armRodB[bay] != null) armRodB[bay].localRotation = Quaternion.Inverse(qFore) * qJackB * armRodBRest[bay];

        float clawDeg = Sb91Domain.ClawCloseDeg * claw01[bay];
        for (int t = 0; t < 4; t++)
        {
            Transform talon = talons[bay * 4 + t];
            if (talon != null)
                talon.localRotation = Quaternion.AngleAxis(+clawDeg, TalonAxesUnity[t]) * talonRest[bay * 4 + t];
        }
    }

    private void ApplyHoodPose(int bay, Sb91FighterKind kind)
    {
        if (hoods[bay] == null) return;
        float sy = Sb91Domain.HoodScaleY(hood01[bay], kind);
        Vector3 rs = hoodRestScale[bay];
        hoods[bay].localScale = new Vector3(rs.x, rs.y * sy, rs.z);
        float shiftZ = -Sb91Domain.HoodForeShiftGenX(kind); // gen +x_aft -> unity -z_fwd
        hoods[bay].localPosition = hoodRestPos[bay] + new Vector3(0f, 0f, shiftZ);
    }

    private void ApplyGuideLamps(int bay, Sb91BerthState st)
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        bool open = doors01[bay] > 0.2f || arm01[bay] > 0.1f;
        bool recovering = st == Sb91BerthState.Recovering;
        bool launching = st == Sb91BerthState.Launching;
        bool ready = open && (recovering || launching) && DeckReady;

        SetGuide(guideGreen[bay], ready ? GuideGreenOn : GuideOff, ready);
        SetGuide(guideAmber[bay], open && !ready ? GuideAmberOn : GuideOff, open && !ready);
        SetGuide(guideRed[bay], !DeckReady && (recovering || launching) ? GuideRedOn : GuideOff, !DeckReady && (recovering || launching));
    }

    private void SetGuide(Renderer r, Color col, bool on)
    {
        if (r == null) return;
        guideMpb.SetColor(ShaderIds.BaseColor, col);
        guideMpb.SetColor(ShaderIds.EmissionColor, on ? col * 2.5f : Color.black);
        r.SetPropertyBlock(guideMpb);
    }

    private void StepSlatsAndFans(float dt)
    {
        bool wantSlats = Sb91Domain.CanDeployHighLift(sweepFrac, aircraft.speed, aircraft.gearDeployed);
        slats01 = Mathf.MoveTowards(slats01, wantSlats ? 1f : 0f, dt / 3.5f);

        void PoseSlat(Transform t, Vector3 restPos, Quaternion restRot, Vector3 axis, float shiftXGen, float shiftZGen)
        {
            if (t == null) return;
            // In sb91_pose.py: deg = -SLAT_OUT * slats -> in Unity LH negate angle -> +SLAT_OUT * slats around Unity axis.
            t.localRotation = Quaternion.AngleAxis(+Sb91Domain.SlatMaxDeg * slats01, axis) * restRot;
            t.localPosition = restPos + new Vector3(0f, shiftZGen * slats01, -shiftXGen * slats01);
        }
        PoseSlat(slatR, slatRRestPos, slatRRestRot, SlatAxisR, Sb91Domain.SlatInnerShiftX, Sb91Domain.SlatInnerShiftZ);
        PoseSlat(slatL, slatLRestPos, slatLRestRot, SlatAxisL, Sb91Domain.SlatInnerShiftX, Sb91Domain.SlatInnerShiftZ);
        PoseSlat(slatOutR, slatOutRRestPos, slatOutRRestRot, SlatOutAxisR, Sb91Domain.SlatOuterShiftX, Sb91Domain.SlatOuterShiftZ);
        PoseSlat(slatOutL, slatOutLRestPos, slatOutLRestRot, SlatOutAxisL, Sb91Domain.SlatOuterShiftX, Sb91Domain.SlatOuterShiftZ);

        // Spin engine fans proportional to RPM (inner fans stop cleanly when sleeping!).
        if (!Application.isBatchMode && !GameManager.IsHeadless)
        {
            bool powered = !aircraft.disabled && aircraft.Ignition;
            for (int s = 0; s < 2; s++)
            {
                int outIdx = s == 0 ? 0 : 3;
                int inIdx = s == 0 ? 1 : 2;
                float rpmOut = powered && outIdx < engines.Length && engines[outIdx] != null ? engines[outIdx].GetRPMRatio() : 0f;
                float rpmIn = powered && !innerEnginesSleeping && inIdx < engines.Length && engines[inIdx] != null ? engines[inIdx].GetRPMRatio() : 0f;
                if (fansOut[s] != null && rpmOut > 0.01f) fansOut[s].Rotate(0f, 0f, rpmOut * 1600f * dt, Space.Self);
                if (fansIn[s] != null && rpmIn > 0.01f) fansIn[s].Rotate(0f, 0f, rpmIn * 1600f * dt, Space.Self);
            }
        }
    }

    private void UpdateSweepInterlock()
    {
        ControlInputs inp = aircraft.GetInputs();
        float desired;
        if (forcedSweepFrac >= 0f)
        {
            desired = Sb91Domain.ComputeAllowedSweepFrac(forcedSweepFrac, AnyArmOrLineOut);
            if (swingController != null && Sb91SwingRefs.SwingModeRef != null)
                Sb91SwingRefs.SwingModeRef(swingController) = SwingWingController.SwingWingMode.Manual;
            if (inp != null) inp.customAxis1 = desired;
        }
        else if (inp != null)
        {
            float allowed = Sb91Domain.ComputeAllowedSweepFrac(inp.customAxis1, AnyArmOrLineOut);
            if (AnyArmOrLineOut && inp.customAxis1 > allowed) inp.customAxis1 = allowed;
            desired = allowed;
        }
        else
        {
            desired = 0f;
        }

        if (swingController != null)
            sweepFrac = Mathf.Clamp01(Mathf.InverseLerp(Sb91Domain.WingSweepMinDeg, Sb91Domain.WingSweepMaxDeg, swingController.GetWingAngle()));
        else
            sweepFrac = Mathf.MoveTowards(sweepFrac, desired, Time.fixedDeltaTime / Sb91Domain.WingSweepDurationS);
    }

    private void UpdateInnerEngineSleep(bool powered, float dt)
    {
        ControlInputs inp = aircraft.GetInputs();
        float thr = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        bool wantSleep = hasForceSleepOverride
            ? forceSleepOverride
            : (autoSleepEnabled && powered && Sb91Domain.CanSleepInnerEngines(aircraft.speed, aircraft.GlobalPosition().y, thr, aircraft.gearDeployed, AnyArmOrLineOut));
        innerEnginesSleeping = wantSleep;

        for (int i = 0; i < engines.Length; i++)
        {
            Turbofan fan = engines[i];
            if (fan == null) continue;
            bool isInner = i == 1 || i == 2;
            if (!isInner) continue;

            float scale = innerEnginesSleeping ? 0.02f : 1f;
            fan.staticThrust = baseThrust[i] * scale;
            fan.fuelConsumptionMin = baseFuelMin[i] * scale;
            fan.fuelConsumptionMax = baseFuelMax[i] * scale;
        }
    }

    private void UpdateRcsAndCarriedMass()
    {
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;
        float targetRcs = Sb91Domain.ComputeLiveRcs(AnyBayOpen, AnySternOpen, gearDown, sweepFrac);
        float baseRcs = aircraft.definition != null ? aircraft.definition.radarSize : Sb91Domain.RcsClean;
        float diff = (targetRcs - baseRcs) - appliedRcsDelta;
        if (Mathf.Abs(diff) > 0.001f)
        {
            aircraft.ModifyRCS(diff);
            appliedRcsDelta += diff;
        }
        liveRcs = targetRcs;

        int fightersAboard = 0;
        for (int b = 0; b < Sb91Domain.FighterBayCount; b++)
            if (IsDocked(berthStates[b])) fightersAboard++;
        int dronesAboard = 0;
        for (int s = 0; s < Sb91Domain.DroneBayCount; s++)
            if (IsDocked(berthStates[Sb91Domain.FighterBayCount + s])) dronesAboard++;

        float targetCarried = Sb91Domain.ComputeCarriedMassKg(fightersAboard, dronesAboard, hasWeaponStock: true);
        float massDiff = targetCarried - appliedCarriedMassKg;
        if (Mathf.Abs(massDiff) > 50f && rootPart != null)
        {
            rootPart.ModifyMass(massDiff);
            appliedCarriedMassKg = targetCarried;
        }
    }

    private void UpdateDefenseLasers(Missile threat, float dist, float dt)
    {
        if (!laserState.Lasing || threat == null)
        {
            if (laserBeam != null && laserBeam.enabled) laserBeam.enabled = false;
            if (laserVentral != null) laserVentral.localRotation = Quaternion.Slerp(laserVentral.localRotation, laserVentralRest, dt * 4f);
            if (laserDorsal != null) laserDorsal.localRotation = Quaternion.Slerp(laserDorsal.localRotation, laserDorsalRest, dt * 4f);
            return;
        }

        Vector3 localThreat = transform.InverseTransformPoint(threat.transform.position);
        bool dorsal = localThreat.y >= 0f;
        Transform turret = dorsal ? laserDorsal : laserVentral;
        Transform muzzle = dorsal ? (muzzleDorsal != null ? muzzleDorsal : laserDorsal) : (muzzleVentral != null ? muzzleVentral : laserVentral);

        if (turret != null)
        {
            Vector3 toThreat = threat.transform.position - turret.position;
            if (toThreat.sqrMagnitude > 0.01f)
                turret.rotation = Quaternion.LookRotation(toThreat.normalized, dorsal ? transform.up : -transform.up);
        }

        if (laserBeam != null && muzzle != null && !Application.isBatchMode && !GameManager.IsHeadless)
        {
            laserBeam.enabled = true;
            laserBeam.SetPosition(0, muzzle.position);
            laserBeam.SetPosition(1, threat.transform.position);
            float w = 0.028f + 0.018f * Mathf.Abs(Mathf.Sin(Time.time * 58f));
            laserBeam.startWidth = w;
            laserBeam.endWidth = w * 1.5f;
        }

        int id = threat.GetInstanceID();
        laseTimers.TryGetValue(id, out float elapsed);
        elapsed += dt;
        laseTimers[id] = elapsed;

        bool simMissile = threat.LocalSim || GameAccess.IsServer();
        try
        {
            if (IrThreats.IsIrSeeker(threat, out IRSeeker ir) && ir != null)
            {
                if (simMissile && GameRefs.NativeCore.IrSeekerDazzleAmountRef != null)
                {
                    float added = Mathf.Lerp(140f, 45f, Mathf.InverseLerp(300f, Sb91Domain.LaserRangeM, dist)) * dt;
                    GameRefs.NativeCore.IrSeekerDazzleAmountRef(ir) += added;
                }
                if (elapsed >= Sb91Domain.LaserBreakSeconds)
                {
                    if (simMissile)
                    {
                        if (GameRefs.NativeCore.IrSeekerIRTargetRef != null) GameRefs.NativeCore.IrSeekerIRTargetRef(ir) = null;
                        if (GameRefs.NativeCore.IrSeekerLoseLockFn != null) GameRefs.NativeCore.IrSeekerLoseLockFn(ir);
                        else threat.SetTarget(null);
                    }
                    blindedMissiles.Add(id);
                    laseTimers.Remove(id);
                    laserDefeatedCount++;
                    if (GameManager.IsLocalAircraft(aircraft))
                        HudBus.Notice("sys", HudTone.Ready, "SB-91 LASER: IR MISSILE BLINDED");
                }
            }
            else if (elapsed >= Sb91Domain.LaserBreakSeconds)
            {
                if (simMissile) threat.SetTarget(null);
                blindedMissiles.Add(id);
                laseTimers.Remove(id);
                laserDefeatedCount++;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Sb91.DefenseLaser", ex);
        }
    }

    private void UpdateGearJacks()
    {
        void AimPair(Transform body, Transform rod, Quaternion bodyRest, Quaternion rodRest)
        {
            if (body == null || rod == null) return;
            Vector3 d = rod.position - body.position;
            if (d.sqrMagnitude < 1e-4f) return;
            body.rotation = Quaternion.LookRotation(d.normalized, transform.up) * bodyRest;
            rod.rotation = Quaternion.LookRotation(-d.normalized, transform.up) * rodRest;
        }
        // Only recompute when gear is folding or unfolded (cheap 3 vector lookups).
        AimPair(jackN, jackRodN, jackNRest, jackRodNRest);
        AimPair(jackL, jackRodL, jackLRest, jackRodLRest);
        AimPair(jackR, jackRodR, jackRRest, jackRodRRest);
    }

    private void UpdateSternCables()
    {
        for (int s = 0; s < 2; s++)
        {
            LineRenderer lr = sternCables[s];
            if (lr == null) continue;
            bool show = reel01[s] > 0.01f && lineStarts[s] != null && baskets[s] != null;
            if (lr.enabled != show) lr.enabled = show;
            if (!show) continue;
            Vector3 p0 = lineStarts[s].position;
            Vector3 p1 = baskets[s].position;
            lr.SetPosition(0, p0);
            lr.SetPosition(1, Vector3.Lerp(p0, p1, 0.5f) - transform.up * (0.45f * reel01[s]));
            lr.SetPosition(2, p1);
        }
    }

    // ---- Setup & Helpers ----

    private void CacheRestPoses()
    {
        for (int b = 0; b < 2; b++)
        {
            if (armTurn[b] != null) armTurnRest[b] = armTurn[b].localRotation;
            if (armUpper[b] != null) armUpperRest[b] = armUpper[b].localRotation;
            if (armFore[b] != null) armForeRest[b] = armFore[b].localRotation;
            if (armFoot[b] != null) armFootRest[b] = armFoot[b].localRotation;
            if (armJackA[b] != null) armJackARest[b] = armJackA[b].localRotation;
            if (armRodA[b] != null) armRodARest[b] = armRodA[b].localRotation;
            if (armJackB[b] != null) armJackBRest[b] = armJackB[b].localRotation;
            if (armRodB[b] != null) armRodBRest[b] = armRodB[b].localRotation;
            if (hoods[b] != null) { hoodRestPos[b] = hoods[b].localPosition; hoodRestScale[b] = hoods[b].localScale; }
            for (int t = 0; t < 4; t++)
                if (talons[b * 4 + t] != null) talonRest[b * 4 + t] = talons[b * 4 + t].localRotation;
            for (int f = 0; f < Sb91Domain.FingerCount; f++)
            {
                int idx = b * Sb91Domain.FingerCount + f;
                if (fingersL[idx] != null) { fingerRestPosL[idx] = fingersL[idx].localPosition; fingerRestScaleL[idx] = fingersL[idx].localScale; }
                if (fingersR[idx] != null) { fingerRestPosR[idx] = fingersR[idx].localPosition; fingerRestScaleR[idx] = fingersR[idx].localScale; }
            }
        }
        for (int s = 0; s < 2; s++)
        {
            if (sternFlaps[s] != null) sternFlapRest[s] = sternFlaps[s].localRotation;
            if (reels[s] != null) reelRest[s] = reels[s].localRotation;
            if (baskets[s] != null) basketRestPos[s] = baskets[s].localPosition;
            if (shutters[s] != null) shutterRestScale[s] = shutters[s].localScale;
            if (lidUp[s] != null) lidUpRest[s] = lidUp[s].localRotation;
            if (lidLow[s] != null) lidLowRest[s] = lidLow[s].localRotation;
        }
        if (slatL != null) { slatLRestPos = slatL.localPosition; slatLRestRot = slatL.localRotation; }
        if (slatR != null) { slatRRestPos = slatR.localPosition; slatRRestRot = slatR.localRotation; }
        if (slatOutL != null) { slatOutLRestPos = slatOutL.localPosition; slatOutLRestRot = slatOutL.localRotation; }
        if (slatOutR != null) { slatOutRRestPos = slatOutR.localPosition; slatOutRRestRot = slatOutR.localRotation; }
        if (laserVentral != null) laserVentralRest = laserVentral.localRotation;
        if (laserDorsal != null) laserDorsalRest = laserDorsal.localRotation;

        Quaternion CaptureAimOffset(Transform body, Transform target)
        {
            if (body == null || target == null) return Quaternion.identity;
            Vector3 d = target.position - body.position;
            if (d.sqrMagnitude < 1e-4f) return Quaternion.identity;
            return Quaternion.Inverse(Quaternion.LookRotation(d.normalized, transform.up)) * body.rotation;
        }
        jackNRest = CaptureAimOffset(jackN, jackRodN);
        jackRodNRest = CaptureAimOffset(jackRodN, jackN);
        jackLRest = CaptureAimOffset(jackL, jackRodL);
        jackRodLRest = CaptureAimOffset(jackRodL, jackL);
        jackRRest = CaptureAimOffset(jackR, jackRodR);
        jackRodRRest = CaptureAimOffset(jackRodR, jackR);
    }

    private void CacheEngines()
    {
        engines = GetComponentsInChildren<Turbofan>(true);
        Array.Sort(engines, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
        baseFuelMin = new float[engines.Length];
        baseFuelMax = new float[engines.Length];
        baseThrust = new float[engines.Length];
        for (int i = 0; i < engines.Length; i++)
        {
            if (engines[i] == null) continue;
            baseFuelMin[i] = engines[i].fuelConsumptionMin;
            baseFuelMax[i] = engines[i].fuelConsumptionMax;
            baseThrust[i] = engines[i].staticThrust;
        }
    }

    private void CacheParasiteVisuals()
    {
        string[] bays = { "F", "A" };
        for (int b = 0; b < 2; b++)
        {
            Transform parent = hookPoints[b] != null ? hookPoints[b] : fighterSlots[b];
            if (parent == null) continue;
            fighterVisuals[b][0] = parent.Find("SB91BayFighter_Fighter1_" + bays[b]);
            fighterVisuals[b][1] = parent.Find("SB91BayFighter_SmallFighter1_" + bays[b]);
        }
        string[] sides = { "L", "R" };
        for (int s = 0; s < 2; s++)
            if (droneSlots[s] != null)
                droneVisuals[s] = droneSlots[s].Find("SB91SternDrone_" + sides[s]);
    }

    private void RefreshParasiteVisuals()
    {
        if (GameManager.IsHeadless) return;
        for (int b = 0; b < Sb91Domain.FighterBayCount; b++)
        {
            bool show = IsDocked(berthStates[b]) || berthStates[b] == Sb91BerthState.Launching;
            int wantKind = (int)fighterKinds[b];
            for (int k = 0; k < 2; k++)
            {
                Transform v = fighterVisuals[b][k];
                if (v != null && v.gameObject.activeSelf != (show && k == wantKind))
                    v.gameObject.SetActive(show && k == wantKind);
            }
        }
        for (int s = 0; s < Sb91Domain.DroneBayCount; s++)
        {
            Sb91BerthState st = berthStates[Sb91Domain.FighterBayCount + s];
            bool show = (IsDocked(st) || st == Sb91BerthState.Launching) && sternFlap01[s] > 0.03f;
            if (droneVisuals[s] != null && droneVisuals[s].gameObject.activeSelf != show)
                droneVisuals[s].gameObject.SetActive(show);
        }
    }

    private void BuildLineRenderers()
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Sprites/Default");
        if (unlit == null) return;

        beamMaterial = new Material(unlit) { name = "SB91_DefenseLaserBeam" };
        if (beamMaterial.HasProperty(ShaderIds.BaseColor)) beamMaterial.SetColor(ShaderIds.BaseColor, new Color(1.0f, 0.25f, 0.12f, 0.92f));
        if (beamMaterial.HasProperty(ShaderIds.Color)) beamMaterial.SetColor(ShaderIds.Color, new Color(1.0f, 0.25f, 0.12f, 0.92f));
        var beamGo = new GameObject("SB91_DefenseLaser");
        beamGo.transform.SetParent(transform, false);
        laserBeam = beamGo.AddComponent<LineRenderer>();
        laserBeam.positionCount = 2;
        laserBeam.useWorldSpace = true;
        laserBeam.sharedMaterial = beamMaterial;
        laserBeam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laserBeam.receiveShadows = false;
        laserBeam.enabled = false;

        cableMaterial = new Material(unlit) { name = "SB91_SternCable" };
        if (cableMaterial.HasProperty(ShaderIds.BaseColor)) cableMaterial.SetColor(ShaderIds.BaseColor, new Color(0.18f, 0.20f, 0.22f, 1f));
        for (int s = 0; s < 2; s++)
        {
            var go = new GameObject("SB91_SternCable_" + (s == 0 ? "L" : "R"));
            go.transform.SetParent(transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 3;
            lr.useWorldSpace = true;
            lr.startWidth = 0.045f;
            lr.endWidth = 0.035f;
            lr.sharedMaterial = cableMaterial;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.enabled = false;
            sternCables[s] = lr;
        }
    }

    private int FindDockSlot(Aircraft craft)
    {
        if (aircraft == null || !aircraft.IsServer || aircraft.disabled || craft == null || craft.disabled ||
            craft.NetworkHQ != aircraft.NetworkHQ || craft.definition == null)
            return -1;
        string key = craft.definition.jsonKey;
        bool isFighter = string.Equals(key, "Fighter1", StringComparison.Ordinal) || string.Equals(key, "SmallFighter1", StringComparison.Ordinal);
        bool isDrone = string.Equals(key, Sb91Domain.DroneKey, StringComparison.Ordinal);
        if (!isFighter && !isDrone) return -1;

        int from = isFighter ? 0 : Sb91Domain.FighterBayCount;
        int to = isFighter ? Sb91Domain.FighterBayCount : Sb91Domain.TotalBerthCount;
        for (int i = from; i < to; i++)
            if (berthStates[i] == Sb91BerthState.Airborne && released[i] == craft) return i;
        for (int i = from; i < to; i++)
            if (berthStates[i] == Sb91BerthState.Empty || (berthStates[i] == Sb91BerthState.Airborne && (released[i] == null || released[i].disabled))) return i;
        return -1;
    }

    private bool CanRecallSlot(int slot)
    {
        if (aircraft == null || !aircraft.IsServer || aircraft.disabled || berthStates[slot] != Sb91BerthState.Airborne) return false;
        Aircraft craft = released[slot];
        return craft != null && !craft.disabled && craft.rb != null && craft.Player == null &&
               craft.NetworkHQ == aircraft.NetworkHQ &&
               (craft.transform.position - transform.position).sqrMagnitude <= 25000f * 25000f;
    }

    private void ResetRcsDelta()
    {
        if (aircraft != null && Mathf.Abs(appliedRcsDelta) > 0.001f)
            aircraft.ModifyRCS(-appliedRcsDelta);
        appliedRcsDelta = 0f;
    }

    private void ResetCarriedMass()
    {
        if (rootPart != null && Mathf.Abs(appliedCarriedMassKg) > 1f)
            rootPart.ModifyMass(-appliedCarriedMassKg);
        appliedCarriedMassKg = 0f;
    }

    private static bool IsDocked(Sb91BerthState st) =>
        st == Sb91BerthState.Ready || st == Sb91BerthState.Servicing || st == Sb91BerthState.Stowing || st == Sb91BerthState.Boarding;

    private static Sb91FighterKind KindFromKey(string key) =>
        string.Equals(key, "SmallFighter1", StringComparison.Ordinal) ? Sb91FighterKind.Fs20 : Sb91FighterKind.Fs12;

    private static Quaternion AimFromGen(
        float a0x, float a0z, float b0x, float b0z,
        float a1x, float a1z, float b1x, float b1z)
    {
        // Generator (dx_aft, 0, dz_up) -> Unity (0, +dz, -dx).
        Vector3 d0 = new Vector3(0f, b0z - a0z, -(b0x - a0x));
        Vector3 d1 = new Vector3(0f, b1z - a1z, -(b1x - a1x));
        if (d0.sqrMagnitude < 1e-6f || d1.sqrMagnitude < 1e-6f) return Quaternion.identity;
        return Quaternion.FromToRotation(d0.normalized, d1.normalized);
    }

    private static Vector3[] BuildTalonAxes()
    {
        var arr = new Vector3[4];
        (float sx, float sy)[] corners = { (1f, 1f), (1f, -1f), (-1f, 1f), (-1f, -1f) };
        for (int i = 0; i < 4; i++)
        {
            // sb91_pose.py: q = unit(sx*0.60, sy*0.80, 0), axis_gen = cross(q, (0, 0, 1)) = (q_y, -q_x, 0).
            Vector2 q = new Vector2(corners[i].sx * 0.60f, corners[i].sy * 0.80f).normalized;
            // GenDirToUnity(gx=q.y, gy=-q.x, gz=0) = (-q.x, 0, -q.y).
            arr[i] = new Vector3(-q.x, 0f, -q.y).normalized;
        }
        return arr;
    }
}

/// <summary>
/// Datalink departure &amp; recovery autopilot for an AI parasite fighter or stern UCAV operating from an SB-91 Needletail.
/// </summary>
[DefaultExecutionOrder(200)]
internal sealed class Sb91ParasiteCapture : MonoBehaviour
{
    private const int Marshal = 0, Lineup = 1, Settle = 2, Clear = 3;
    private const float MaxRecoverySeconds = 320f;

    private Sb91Systems carrierSys;
    private int slot;
    private bool departing;
    private Aircraft self;
    private Pilot pilot;
    private PilotBaseState previousState;
    private DatalinkState datalink;
    private bool guiding, wasComplex, latched, finished, corridorActive;
    private int phase, simplifiedFrame;
    private float started, settled;
    private Vector3 launchLocal, relVel;
    private readonly List<(Collider Craft, Collider Carrier)> ignored = new List<(Collider, Collider)>();

    private void Awake() => self = GetComponent<Aircraft>();
    private void OnDisable() => RestorePilot();

    internal bool Begin(Sb91Systems owner, int berthSlot, bool departing)
    {
        if (self == null || self.rb == null || !self.IsServer || self.disabled || self.Player != null)
        {
            Destroy(this);
            return false;
        }
        carrierSys = owner;
        slot = berthSlot;
        this.departing = departing;
        started = Time.time;
        launchLocal = owner.transform.InverseTransformPoint(owner.HookWorldPosition(slot));
        if (departing) SetCorridorIgnored(true);
        return true;
    }

    internal void WaveOff()
    {
        if (departing || finished || latched) return;
        phase = Clear;
    }

    internal void Cancel()
    {
        if (finished) return;
        finished = true;
        RestorePilot();
        if (!departing && !latched && carrierSys != null) carrierSys.CancelCapture(slot);
        Destroy(this);
    }

    private void FixedUpdate()
    {
        if (finished || latched) return;
        if (carrierSys == null || carrierSys.Owner == null || carrierSys.Owner.disabled || carrierSys.Owner.rb == null ||
            self == null || self.disabled || self.rb == null || self.Player != null ||
            carrierSys.ReleasedAt(slot) != self)
        {
            Cancel();
            return;
        }

        if (!guiding && !TakePilot())
        {
            if (Time.time - started > 1.2f) Cancel();
            return;
        }

        Transform deck = carrierSys.transform;
        Rigidbody body = self.rb;
        Vector3 actual = deck.InverseTransformPoint(body.position);
        Vector3 hook = deck.InverseTransformPoint(carrierSys.HookWorldPosition(slot));

        if (departing)
        {
            bool below = actual.y <= launchLocal.y - 18f;
            SetCorridorIgnored(!below);
            float side = slot % 2 == 0 ? -45f : 45f;
            Vector3 aim = launchLocal + (below ? new Vector3(side, -32f, 165f) : new Vector3(0f, -24f, 10f));
            Guide(body, aim - actual, 0.45f, below ? 36f : 12f, 10f, alignDeck: false);
            if (below && (actual.z > launchLocal.z + 135f || Time.time - started > 14f))
            {
                if (carrierSys.Owner.weaponManager != null)
                    MegaplaneBay.AssignHostileTargets(self, carrierSys.Owner.weaponManager.GetTargetList(), carrierSys.Owner.NetworkHQ);
                Cancel();
            }
            return;
        }

        if (Time.time - started > MaxRecoverySeconds || self.radarAlt < 90f)
        {
            Cancel();
            return;
        }

        bool isDrone = slot >= Sb91Domain.FighterBayCount;
        SetCorridorIgnored(phase == Settle || phase == Lineup);
        Vector3 gate = isDrone
            ? new Vector3(slot == 2 ? -18f : 18f, hook.y - 6f, hook.z - 140f)
            : new Vector3(slot == 0 ? -55f : 55f, hook.y - 50f, hook.z - 220f);

        switch (phase)
        {
            case Marshal:
                Guide(body, gate - actual, 0.14f, Mathf.Clamp((gate - actual).magnitude * 0.05f, 80f, 200f), 16f, alignDeck: false);
                if ((gate - actual).sqrMagnitude < 16f * 16f && carrierSys.CanEnterCatch(slot)) phase = Lineup;
                break;
            case Lineup:
                Vector3 pre = hook + (isDrone ? new Vector3(0f, -1.5f, -22f) : new Vector3(0f, -14f, -10f));
                Guide(body, pre - actual, 0.35f, 22f, 9f, alignDeck: true);
                if ((pre - actual).sqrMagnitude < 3.5f * 3.5f) phase = Settle;
                break;
            case Settle:
                Vector3 err = hook - actual;
                Guide(body, err, 0.95f, 3.5f, 3.5f, alignDeck: true);
                float relSpd = (body.linearVelocity - carrierSys.Owner.rb.linearVelocity).magnitude;
                if (Sb91Domain.IsInsideCatchBox(err.x, err.y, err.z, relSpd))
                {
                    settled += Time.fixedDeltaTime;
                    if (settled >= 0.55f)
                    {
                        latched = true;
                        if (!carrierSys.LatchCraft(slot, self)) { latched = false; phase = Clear; }
                    }
                }
                else settled = 0f;
                break;
            case Clear:
                Vector3 away = new Vector3(actual.x, hook.y - 35f, hook.z - 120f);
                Guide(body, away - actual, 0.35f, 28f, 9f, alignDeck: false);
                if (actual.y < hook.y - 28f && actual.z < hook.z - 90f) Cancel();
                break;
        }
    }

    private void Guide(Rigidbody body, Vector3 localError, float gain, float maxSpd, float accel, bool alignDeck)
    {
        float dt = Time.fixedDeltaTime;
        Vector3 desired = Vector3.ClampMagnitude(localError * gain, maxSpd);
        Vector3 cmd = Vector3.MoveTowards(relVel, desired, accel * dt);
        Quaternion deckRot = carrierSys.transform.rotation;
        Vector3 worldVel = carrierSys.Owner.rb.linearVelocity + deckRot * cmd;
        body.linearVelocity = worldVel;
        body.angularVelocity = Vector3.zero;
        Quaternion targetRot = alignDeck || worldVel.sqrMagnitude < 1f ? deckRot : Quaternion.LookRotation(worldVel, Vector3.up);
        body.MoveRotation(Quaternion.RotateTowards(body.rotation, targetRot, (alignDeck ? 16f : 28f) * dt));
        relVel = cmd;
    }

    private void SetCorridorIgnored(bool ignore)
    {
        if (ignore == corridorActive) return;
        if (ignore && self != null && carrierSys != null && carrierSys.Owner != null)
        {
            corridorActive = true;
            List<Collider> fCols = AircraftParts.Find<Collider>(self);
            List<Collider> cCols = AircraftParts.Find<Collider>(carrierSys.Owner);
            for (int c = 0; c < cCols.Count; c++)
            {
                if (cCols[c] == null || !cCols[c].enabled || cCols[c].isTrigger) continue;
                for (int f = 0; f < fCols.Count; f++)
                {
                    if (fCols[f] == null || !fCols[f].enabled || fCols[f].isTrigger) continue;
                    Physics.IgnoreCollision(fCols[f], cCols[c], true);
                    ignored.Add((fCols[f], cCols[c]));
                }
            }
        }
        else
        {
            corridorActive = false;
            for (int i = 0; i < ignored.Count; i++)
                if (ignored[i].Craft != null && ignored[i].Carrier != null)
                    Physics.IgnoreCollision(ignored[i].Craft, ignored[i].Carrier, false);
            ignored.Clear();
        }
    }

    private bool TakePilot()
    {
        pilot = null;
        if (self.pilots != null)
        {
            for (int i = 0; i < self.pilots.Length; i++)
                if (self.pilots[i] != null && !self.pilots[i].dead && self.pilots[i].currentState != null) { pilot = self.pilots[i]; break; }
        }
        if (pilot == null) return false;
        previousState = pilot.currentState;
        datalink = new DatalinkState(departing);
        pilot.SwitchState(datalink);
        if (pilot.currentState != datalink) return false;
        guiding = true;
        wasComplex = !self.simplePhysics;
        if (wasComplex) self.SetSimplePhysics();
        simplifiedFrame = Time.frameCount;
        relVel = Quaternion.Inverse(carrierSys.transform.rotation) * (self.rb.linearVelocity - carrierSys.Owner.rb.linearVelocity);
        return true;
    }

    private void RestorePilot()
    {
        SetCorridorIgnored(false);
        if (!guiding) return;
        guiding = false;
        if (latched || self == null || self.disabled) return;
        if (wasComplex && self.simplePhysics)
        {
            if (Time.frameCount > simplifiedFrame) self.SetComplexPhysics();
            else RestoreComplexNextFrame(self).Forget();
        }
        if (pilot != null && !pilot.dead && pilot.currentState == datalink) pilot.SwitchState(previousState);
    }

    private static async UniTask RestoreComplexNextFrame(Aircraft craft)
    {
        await UniTask.NextFrame();
        if (craft != null && !craft.disabled && craft.simplePhysics) craft.SetComplexPhysics();
    }

    private sealed class DatalinkState : PilotBaseState
    {
        public DatalinkState(bool launch) => stateDisplayName = launch ? "Needletail departure" : "Needletail recovery";

        public override void EnterState(Pilot owner)
        {
            Initialize(owner);
            if (aircraft.gearState != LandingGear.GearState.LockedRetracted) aircraft.SetGear(false);
        }

        public override void UpdateState(Pilot owner) { }
        public override void LeaveState() { }

        public override void FixedUpdateState(Pilot owner)
        {
            controlInputs.pitch = controlInputs.roll = controlInputs.yaw = controlInputs.brake = 0f;
            controlInputs.throttle = 0.55f;
            aircraft.FilterInputs();
        }
    }
}
