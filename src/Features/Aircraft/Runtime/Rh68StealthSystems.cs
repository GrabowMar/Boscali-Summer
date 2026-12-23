using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Dynamic stealth signature, dorsal Shuriken DIRCM laser turret, conformal nose AESA EMCON,
/// chine LED blanking, 30 m NOE TFR lookahead scanner, and CCA drone-link synoptic feed for RH-68 «Sparrowhawk».
/// Enforces additive Unit.ModifyRCS invariant (clean stealth cruise 0.0055).
/// </summary>
internal sealed class Rh68StealthSystems : MonoBehaviour
{
    private const float ScanIntervalSeconds = 0.20f;
    private const float TfrLookaheadM = 200f;

    private static readonly string[] EmconLabels = { "PASSIVE LO", "ACTIVE AESA", "EMCON SILENT" };
    // Crisp cool ice-white / pale-cyan (#D8F4FF) stealth formation glow (contrasts brushed-gold nose chine; cuts dark in EMCON Silent).
    private static readonly Color ChineLedBaseColor = new Color(0.847f, 0.957f, 1.0f, 1f);
    private static readonly Color ChineLedOffBaseColor = new Color(0.08f, 0.10f, 0.13f, 1f);
    private static readonly Color ChineLedActiveColor = ChineLedBaseColor * 1.85f;

    private readonly Rh68StealthSuiteState state = new Rh68StealthSuiteState();
    private readonly List<Missile> trackedMissiles = new List<Missile>(8);
    private readonly Dictionary<int, float> laseTimers = new Dictionary<int, float>(8);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform dircmHead;
    [SerializeField] private Quaternion dircmRestLocalRot = Quaternion.identity;
    [SerializeField] private Renderer chineLedsRenderer;

    private Rh68Propulsion propulsion;
    private Rh68WeaponBays weaponBays;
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
        if (dircmHead != null) dircmRestLocalRot = dircmHead.localRotation;
        if (nodes.TryGetValue("BS_RH68_ChineLEDs", out Transform ledTf) && ledTf != null)
            chineLedsRenderer = ledTf.GetComponent<Renderer>();
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<Rh68Propulsion>();
        weaponBays = GetComponent<Rh68WeaponBays>();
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
            aircraft.onRegisterMissile += OnMissileRegistered;
            aircraft.onDeregisterMissile += OnMissileDeregistered;
        }
        ApplyRadarEmcon();
    }

    private void OnDisable()
    {
        if (aircraft != null)
        {
            aircraft.onInitialize -= ApplyRadarEmcon;
            aircraft.onRegisterMissile -= OnMissileRegistered;
            aircraft.onDeregisterMissile -= OnMissileDeregistered;
        }
        if (qclBeam != null) qclBeam.enabled = false;
        trackedMissiles.Clear();
        laseTimers.Clear();
    }

    private void OnMissileRegistered(Missile missile)
    {
        if (missile == null || trackedMissiles.Contains(missile)) return;
        trackedMissiles.Add(missile);
    }

    private void OnMissileDeregistered(Missile missile)
    {
        if (missile == null) return;
        trackedMissiles.Remove(missile);
        laseTimers.Remove(missile.GetInstanceID());
    }

    internal void SetEmconMode(Rh68EmconMode mode, bool announce = true)
    {
        if (state.EmconMode == mode) return;
        state.SetEmcon(mode);
        ApplyRadarEmcon();
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say("RH-68 EMCON: " + EmconLabel(mode));
    }

    internal void ApplyRemoteEmcon(Rh68EmconMode mode)
    {
        if (state.EmconMode == mode) return; // the periodic resend must not undo the stock radar key
        state.SetEmcon(mode);
        ApplyRadarEmcon();
    }

    internal void SetTfrNoe(bool on, bool announce = true)
    {
        if (state.TfrNoeEnabled == on) return;
        state.SetTfrNoe(on);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say(on ? "NOE TERRAIN FOLLOW: 30M HOLD ON" : "NOE TERRAIN FOLLOW: OFF");
    }

    internal void ApplyRemoteTfrNoe(bool on) => state.SetTfrNoe(on);

    internal void SetCcaLink(bool on, bool announce = true)
    {
        if (state.CcaAutonomousLink == on) return;
        state.SetCcaLink(on);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Rh68Control.Say(on ? "CCA MESH DATALINK: AUTONOMOUS SYNC ACTIVE" : "CCA MESH DATALINK: STANDBY");
    }

    internal void ApplyRemoteCcaLink(bool on) => state.SetCcaLink(on);

    private void ApplyRadarEmcon()
    {
        if (noseRadar == null) return;
        // PassiveLo (default) and EmconSilent both suppress active AESA transmission; only ActiveAesa transmits.
        noseRadar.activated = state.RadarAllowed;
    }

    private void FixedUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.fixedDeltaTime;
        bool powered = !aircraft.disabled && aircraft.Ignition;
        float tiltDeg = propulsion != null ? propulsion.TiltDeg : 0f;
        float rpmRatio = propulsion != null ? propulsion.RotorRpmRatio : 0f;
        bool flankOpen = weaponBays != null && weaponBays.FlankOpen;
        bool bellyOpen = weaponBays != null && weaponBays.BellyOpen;
        bool vlsOpen = weaponBays != null && weaponBays.NoseVlsOpen;
        bool chinGunOut = weaponBays != null && weaponBays.ChinGunOut;
        bool eoirDeployed = weaponBays != null && weaponBays.EoirDeployed;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;

        Missile activeIrThreat = FindNearestIrThreat(out float threatDist);
        int activeStubStations = weaponBays != null ? weaponBays.ActiveStubStoreCount : 0;
        state.Step(dt, powered, tiltDeg, rpmRatio, flankOpen, bellyOpen, vlsOpen, chinGunOut, gearDown, eoirDeployed, activeIrThreat != null, activeStubStations);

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

    private Missile FindNearestIrThreat(out float bestDist)
    {
        bestDist = Rh68StealthSuiteState.DircmRangeM;
        Missile best = null;
        Vector3 myPos = transform.position;
        for (int i = trackedMissiles.Count - 1; i >= 0; i--)
        {
            Missile m = trackedMissiles[i];
            if (m == null || m.disabled || !m.gameObject.activeInHierarchy)
            {
                trackedMissiles.RemoveAt(i);
                continue;
            }
            if (!IsIrSeekerMissile(m, out _)) continue;
            float dist = Vector3.Distance(myPos, m.transform.position);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = m;
            }
        }
        return best;
    }

    private static bool IsIrSeekerMissile(Missile m, out IRSeeker irSeeker)
    {
        irSeeker = null;
        if (m == null) return false;
        if (GameRefs.NativeCore.MissileSeekerField != null)
        {
            object raw = GameRefs.NativeCore.MissileSeekerField.GetValue(m);
            if (raw is IRSeeker found)
            {
                irSeeker = found;
                return true;
            }
        }
        string seekerType = m.GetSeekerType();
        return !string.IsNullOrEmpty(seekerType) && seekerType.IndexOf("IR", StringComparison.OrdinalIgnoreCase) >= 0;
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
            emitter.rotation = Quaternion.LookRotation((threat.transform.position - emitter.position).normalized, transform.up);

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
            if (IsIrSeekerMissile(threat, out IRSeeker ir) && ir != null)
            {
                if (simulatesMissile && GameRefs.NativeCore.IrSeekerDazzleAmount != null)
                {
                    float curDazzle = (float)GameRefs.NativeCore.IrSeekerDazzleAmount.GetValue(ir);
                    float added = Mathf.Lerp(125f, 38f, Mathf.InverseLerp(250f, Rh68StealthSuiteState.DircmRangeM, dist)) * dt;
                    GameRefs.NativeCore.IrSeekerDazzleAmount.SetValue(ir, curDazzle + added);
                }

                if (elapsed >= Rh68StealthSuiteState.DircmLaseBreakSeconds)
                {
                    if (simulatesMissile)
                    {
                        if (GameRefs.NativeCore.IrSeekerIRTarget != null)
                            GameRefs.NativeCore.IrSeekerIRTarget.SetValue(ir, null);
                        if (GameRefs.NativeCore.IrSeekerLoseLock != null)
                            GameRefs.NativeCore.IrSeekerLoseLock.Invoke(ir, null);
                        else
                            threat.SetTarget(null);
                    }

                    trackedMissiles.Remove(threat);
                    laseTimers.Remove(id);
                    irDefeatedCount++;
                    if (GameManager.IsLocalAircraft(aircraft))
                        Rh68Control.Say("DORSAL DIRCM: IR SEEKER BLINDED", 2.5f);
                }
            }
            else if (elapsed >= Rh68StealthSuiteState.DircmLaseBreakSeconds)
            {
                if (simulatesMissile)
                    threat.SetTarget(null);
                trackedMissiles.Remove(threat);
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
        Vector3 horizFwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (horizFwd.sqrMagnitude > 0.01f)
        {
            horizFwd.Normalize();
            Vector3 probeTop = pos + horizFwd * Mathf.Clamp(aircraft.speed * 1.35f, 80f, TfrLookaheadM) + Vector3.up * 3000f;
            float groundY = Datum.LocalSeaY;
            if (Physics.Raycast(probeTop, Vector3.down, out RaycastHit fHit, 3220f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                groundY = Mathf.Max(groundY, fHit.point.y);
            TerrainAheadClearanceM = pos.y - groundY;
        }
        else
        {
            TerrainAheadClearanceM = aircraft.radarAlt;
        }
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
