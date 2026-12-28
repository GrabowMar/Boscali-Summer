using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>How the RH-68 hides: its size on a radar, its transmitter and light strip, the laser against heat seekers, the ground ahead and the drone link.</summary>
internal sealed class Rh68StealthSystems : MonoBehaviour
{
    private const float ScanIntervalSeconds = 0.20f;

    private static readonly string[] EmconLabels = { "PASSIVE", "TRANSMITTING", "SILENT" };
    private static readonly Color ChineLedBaseColor = new Color(0.847f, 0.957f, 1.0f, 1f);
    private static readonly Color ChineLedOffBaseColor = new Color(0.08f, 0.10f, 0.13f, 1f);
    private static readonly Color ChineLedActiveColor = ChineLedBaseColor * 1.85f;

    private readonly Rh68StealthSuiteState state = new Rh68StealthSuiteState();
    private readonly HashSet<int> blinded = new HashSet<int>();
    private readonly Dictionary<int, float> laseTimers = new Dictionary<int, float>(8);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform dircmHead;
    [SerializeField] private Quaternion dircmRestLocalRot = Quaternion.identity, dircmAhead = Quaternion.identity; // as it lies in the model, looking ahead
    [SerializeField] private Renderer chineLedsRenderer;

    private Rh68NoseCells cells;
    private Radar noseRadar;
    private LineRenderer qclBeam;
    private Material qclMaterial;
    private MaterialPropertyBlock chineBlock;
    private float appliedRcsDelta;
    private float nextScanTime;
    private int irDefeatedCount;
    private bool lastChineLit = true;
    private bool chineInitialized;

    internal Rh68EmconMode EmconMode => state.EmconMode;
    internal bool TfrNoe => state.TfrNoeEnabled;
    internal bool CcaLink => state.CcaAutonomousLink;
    internal float DircmCharge => state.DircmCharge;
    internal bool DircmOverheated => state.DircmOverheated;
    internal bool DircmLasing => state.DircmLasing;
    internal int IrMissilesDefeated => irDefeatedCount;
    internal float LiveRcs => state.CurrentRcs;
    internal bool ChineLedsLit => state.ChineLedsLit;
    internal float TerrainAheadClearanceM { get; private set; } = 500f;

    internal int CcaLinkedDrones => AircraftCapabilityState.Drones.Available ? AircraftCapabilityState.Drones.Linkable : 0;
    internal int CcaReadyDrones => AircraftCapabilityState.Drones.Available ? AircraftCapabilityState.Drones.Ready : 0;

    internal static string EmconLabel(Rh68EmconMode mode) => EmconLabels[(int)mode];

    internal void Configure(Aircraft owner, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        if (nodes == null) return;
        nodes.TryGetValue("BS_RH68_Dircm", out dircmHead);
        if (dircmHead != null)
        {
            dircmRestLocalRot = dircmHead.localRotation;
            dircmAhead = Quaternion.Inverse(owner.transform.rotation) * dircmHead.rotation;
        }
        if (nodes.TryGetValue("BS_RH68_ChineLEDs", out Transform ledTf) && ledTf != null)
            chineLedsRenderer = ledTf.GetComponent<Renderer>();
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        cells = GetComponent<Rh68NoseCells>();
        noseRadar = GetComponentInChildren<Radar>(true);
        chineBlock = new MaterialPropertyBlock();
        BuildDircmBeamRenderer();
    }

    private void Start()
    {
        ApplyRadarEmcon();
    }

    private void OnDestroy()
    {
        if (qclMaterial != null) Destroy(qclMaterial);
    }

    private void OnEnable()
    {
        if (aircraft != null)
        {
            aircraft.onInitialize += ApplyRadarEmcon;
        }
        ApplyRadarEmcon();
    }

    private void OnDisable()
    {
        if (aircraft != null) aircraft.onInitialize -= ApplyRadarEmcon;
        if (qclBeam != null) qclBeam.enabled = false;
        blinded.Clear();
        laseTimers.Clear();
    }

    internal void SetEmconMode(Rh68EmconMode mode, bool announce = true)
    {
        if (state.EmconMode == mode) return;
        state.SetEmcon(mode);
        ApplyRadarEmcon();
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say("RADAR AND LIGHTS: " + EmconLabel(mode));
    }

    internal void SetTfrNoe(bool on, bool announce = true)
    {
        if (state.TfrNoeEnabled == on) return;
        state.SetTfrNoe(on);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say(on ? "TERRAIN FOLLOWING: ON" : "TERRAIN FOLLOWING: OFF");
    }

    internal void SetCcaLink(bool on, bool announce = true)
    {
        if (state.CcaAutonomousLink == on) return;
        state.SetCcaLink(on);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say(on ? "DRONE LINK: ON" : "DRONE LINK: OFF");
    }

    private void ApplyRadarEmcon()
    {
        if (noseRadar == null) return;
        noseRadar.activated = state.RadarAllowed;
    }

    private void FixedUpdate()
    {
        if (aircraft == null) return;
        if (noseRadar != null) state.FollowRadar(noseRadar.activated); // on every peer: the key's RPC reaches them all
        float dt = Time.fixedDeltaTime;
        bool powered = !aircraft.disabled && aircraft.Ignition;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;

        Missile activeIrThreat = IrThreats.Nearest(aircraft, transform.position, Rh68StealthSuiteState.DircmRangeM, blinded, out float threatDist);
        state.Step(dt, powered, cells != null && cells.Open01 > 0.05f, gearDown, cells != null ? cells.LoadedPylons : 0, activeIrThreat != null);

        ApplyLiveRcs();
        ApplyChineLeds();
        UpdateDircmEngagement(activeIrThreat, threatDist, dt);

        if (Time.time >= nextScanTime)
        {
            nextScanTime = Time.time + ScanIntervalSeconds;
            ScanNoeLookahead();
        }
    }

    private void ApplyLiveRcs()
    {
        if (aircraft == null) return;
        float baseRcs = aircraft.definition != null ? aircraft.definition.radarSize : Rh68StealthSuiteState.RcsCleanCruise;
        float wantedDelta = state.CurrentRcs - baseRcs;
        float diff = wantedDelta - appliedRcsDelta;
        if (Mathf.Abs(diff) > 0.0004f)
        {
            aircraft.ModifyRCS(diff);
            appliedRcsDelta += diff;
        }
    }

    private void ApplyChineLeds()
    {
        if (chineLedsRenderer == null || chineBlock == null) return;
        bool lit = state.ChineLedsLit;
        if (chineInitialized && lit == lastChineLit) return;
        chineInitialized = true;
        lastChineLit = lit;
        chineBlock.SetColor(ShaderIds.BaseColor, lit ? ChineLedBaseColor : ChineLedOffBaseColor);
        chineBlock.SetColor(ShaderIds.EmissionColor, lit ? ChineLedActiveColor : Color.black);
        chineLedsRenderer.SetPropertyBlock(chineBlock);
    }

    private void UpdateDircmEngagement(Missile threat, float dist, float dt)
    {
        if (!state.DircmLasing || threat == null)
        {
            if (qclBeam != null && qclBeam.enabled) qclBeam.enabled = false;
            if (dircmHead != null)
                dircmHead.localRotation = Quaternion.RotateTowards(dircmHead.localRotation, dircmRestLocalRot, 120f * dt);
            return;
        }

        Transform emitter = dircmHead != null ? dircmHead : transform;
        if (emitter != transform)
            emitter.rotation = Quaternion.LookRotation((threat.transform.position - emitter.position).normalized, transform.up) * dircmAhead;

        if (qclBeam != null && !GameManager.IsHeadless)
        {
            qclBeam.enabled = true;
            qclBeam.SetPosition(0, emitter.position);
            qclBeam.SetPosition(1, threat.transform.position);
            float pulse = 0.016f + 0.012f * Mathf.Abs(Mathf.Sin(Time.time * 54f));
            qclBeam.startWidth = pulse;
            qclBeam.endWidth = pulse * 1.35f;
        }

        int id = threat.GetInstanceID();
        laseTimers.TryGetValue(id, out float elapsed);
        elapsed += dt;
        laseTimers[id] = elapsed;

        // IRSeeker.Seek() runs on the peer simulating the missile (LocalSim: host for AI/host shots, firing client for
        // client shots), so dazzle/LoseLock must run on LocalSim as well as server.
        bool simulatesMissile = threat.LocalSim || GameAccess.IsServer();
        try
        {
            if (IrThreats.IsIrSeeker(threat, out IRSeeker ir) && ir != null)
            {
                if (simulatesMissile && GameRefs.NativeCore.IrSeekerDazzleAmountRef != null)
                {
                    float added = Mathf.Lerp(125f, 38f, Mathf.InverseLerp(250f, Rh68StealthSuiteState.DircmRangeM, dist)) * dt;
                    GameRefs.NativeCore.IrSeekerDazzleAmountRef(ir) += added;
                }

                if (elapsed >= Rh68StealthSuiteState.DircmLaseBreakSeconds)
                {
                    if (simulatesMissile)
                    {
                        if (GameRefs.NativeCore.IrSeekerIRTargetRef != null)
                            GameRefs.NativeCore.IrSeekerIRTargetRef(ir) = null;
                        if (GameRefs.NativeCore.IrSeekerLoseLockFn != null)
                            GameRefs.NativeCore.IrSeekerLoseLockFn(ir);
                        else
                            threat.SetTarget(null);
                    }

                    blinded.Add(id);
                    laseTimers.Remove(id);
                    irDefeatedCount++;
                    if (GameManager.IsLocalAircraft(aircraft))
                        Rh68Control.Say("LASER: HEAT SEEKER BLINDED", 2.5f);
                }
            }
            else if (elapsed >= Rh68StealthSuiteState.DircmLaseBreakSeconds)
            {
                if (simulatesMissile)
                    threat.SetTarget(null);
                blinded.Add(id);
                laseTimers.Remove(id);
                irDefeatedCount++;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Rh68.DircmLase", ex);
        }
    }

    private void ScanNoeLookahead()
    {
        if (aircraft == null) return;
        Vector3 pos = transform.position;
        TerrainAheadClearanceM = TerrainAhead.Clearance(aircraft, pos);
    }

    private void BuildDircmBeamRenderer()
    {
        var go = new GameObject("RH68_DIRCM_QCL_Beam");
        go.transform.SetParent(transform, false);
        qclBeam = go.AddComponent<LineRenderer>();
        qclBeam.useWorldSpace = true;
        qclBeam.positionCount = 2;
        qclBeam.startWidth = 0.018f;
        qclBeam.endWidth = 0.028f;
        qclBeam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        qclBeam.receiveShadows = false;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader != null)
        {
            qclMaterial = new Material(shader) { name = "RH68_DircmLaser" };
            qclMaterial.SetColor(ShaderIds.BaseColor, Color.black);
            qclMaterial.SetColor(ShaderIds.EmissionColor, new Color(2.2f, 0.36f, 2.6f, 1f));
            qclMaterial.EnableKeyword("_EMISSION");
            qclBeam.sharedMaterial = qclMaterial;
        }
        qclBeam.enabled = false;
    }
}
