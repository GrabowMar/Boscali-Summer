using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Near-future stealth special-operations avionics suite for SV-78 Â«ShearwaterÂ»:
///  1. DAIRCM: Dual-head Quantum Cascade Laser (AN/AAQ-45 / CIRCM) blinding inbound IR seekers via Unit.onRegisterMissile
///  2. DRFM-ACS: Active phase cancellation stealth (dynamic Unit.ModifyRCS) & coherent RadarJammer ghosting
///  3. Q-Rotor: Active acoustic flap quiet-hover mode (attenuates rotor/engine AudioSources & IR intensity)
///  4. AURA-1 Adaptive IR Shelf Suppression: dynamically scales the engine nozzles' IR output
///  5. DVEPS 94 GHz mmWave / LiDAR LZ Scanner & 35 m AGL Nap-of-Earth Terrain-Following sensor feed
/// </summary>
internal sealed class Sv78StealthSystems : MonoBehaviour
{
    private const float ScanIntervalSeconds = 0.20f;
    private const float TfrLookaheadM = 220f;

    private static readonly string[] EmconLabels = { "PASSIVE LO", "DRFM CANCEL", "DRFM GHOST" };

    private readonly Sv78StealthSuiteState state = new Sv78StealthSuiteState();
    private readonly List<Missile> trackedMissiles = new List<Missile>(8);
    private readonly Dictionary<int, float> laseTimers = new Dictionary<int, float>(8);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Sv78Propulsion propulsion;
    [SerializeField] private Sv78DoorAndHoistOps ops;
    [SerializeField] private Transform daircmTop;
    [SerializeField] private Transform daircmBot;

    private RadarJammer jammer;
    private LineRenderer qclBeam;
    private Material qclMaterial;
    private JetNozzle[] engineNozzles = Array.Empty<JetNozzle>();
    private float[] baseIrMin = Array.Empty<float>();
    private float[] baseIrMax = Array.Empty<float>();
    private Turbofan turbofan;
    private float baseTurbineVolume, baseFlightVolume;
    private float appliedRcsDelta;
    private float nextLzScanTime;
    private float nextGhostJamPulse;
    private int irDefeatedCount;

    internal Sv78EmconMode RequestedEmcon => state.RequestedEmcon;
    internal Sv78EmconMode EffectiveEmcon => state.EffectiveEmcon;
    internal bool QuietRotor => state.QuietRotorEnabled;
    internal bool TfrNoe => state.TfrNoeEnabled;
    internal float DaircmCharge => state.DaircmCharge;
    internal bool DaircmOverheated => state.DaircmOverheated;
    internal bool DaircmLasing => state.DaircmLasing;
    internal int IrMissilesDefeated => irDefeatedCount;
    internal float DrfmCharge => state.DrfmCharge;
    internal bool DrfmOverheated => state.DrfmOverheated;
    internal float LiveRcs => state.CurrentRcs;
    internal float LiveIrScale => state.CurrentIrScale;

    // Live DVEPS 94 GHz mmWave / LiDAR LZ & Terrain Scanner telemetry
    internal Sv78LzSurfaceKind LzSurface { get; private set; } = Sv78LzSurfaceKind.None;
    internal float LzClearanceM { get; private set; }
    internal float LzSlopeDeg { get; private set; }
    internal string LzStatusText { get; private set; } = "STANDBY";
    internal float TerrainAheadClearanceM { get; private set; } = 500f;

    internal static string EmconLabel(Sv78EmconMode mode) => EmconLabels[(int)mode];

    internal void Configure(Aircraft owner, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        if (nodes != null)
        {
            nodes.TryGetValue("BS_SV78_DAIRCM_Top", out daircmTop);
            nodes.TryGetValue("BS_SV78_DAIRCM_Bot", out daircmBot);
            if (daircmTop == null) nodes.TryGetValue("DAIRCM_Top", out daircmTop);
            if (daircmBot == null) nodes.TryGetValue("DAIRCM_Bot", out daircmBot);
        }
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<Sv78Propulsion>();
        ops = GetComponent<Sv78DoorAndHoistOps>();
        jammer = GetComponentInChildren<RadarJammer>(true);
        BuildQclBeamRenderer();

        DuctedThrustSystem duct = GetComponent<DuctedThrustSystem>();
        if (duct != null && duct.nozzles != null) engineNozzles = duct.nozzles;
        baseIrMin = new float[engineNozzles.Length];
        baseIrMax = new float[engineNozzles.Length];
        for (int i = 0; i < engineNozzles.Length; i++)
        {
            if (engineNozzles[i] == null) continue;
            baseIrMin[i] = engineNozzles[i].IRMin;
            baseIrMax[i] = engineNozzles[i].IRMax;
        }
        if (aircraft != null) baseFlightVolume = aircraft.flightSoundVolume;
        turbofan = GetComponentInChildren<Turbofan>(true);
        if (turbofan != null) baseTurbineVolume = turbofan.turbineAudioVolume;
    }

    private void OnDestroy()
    {
        if (qclMaterial != null) Destroy(qclMaterial);
    }

    private void OnEnable()
    {
        if (aircraft != null)
        {
            aircraft.onRegisterMissile += OnMissileRegistered;
            aircraft.onDeregisterMissile += OnMissileDeregistered;
        }
    }

    private void OnDisable()
    {
        if (aircraft != null)
        {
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

    internal void SetEmconMode(Sv78EmconMode mode, bool announce = true)
    {
        if (state.RequestedEmcon == mode) return;
        state.SetEmcon(mode);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say("SV-78 EMCON: " + EmconLabel(mode));
    }

    internal void ApplyRemoteEmcon(Sv78EmconMode mode) => state.SetEmcon(mode);

    internal void SetQuietRotor(bool on, bool announce = true)
    {
        if (state.QuietRotorEnabled == on) return;
        state.SetQuietRotor(on);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(on ? "Q-ROTOR ACOUSTIC CANCELLATION: ENGAGED" : "Q-ROTOR: STANDARD RPM");
    }

    internal void ApplyRemoteQuietRotor(bool on) => state.SetQuietRotor(on);

    internal void SetTfrNoe(bool on, bool announce = true)
    {
        if (state.TfrNoeEnabled == on) return;
        state.SetTfrNoe(on);
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Sv78Control.Say(on ? "DVEPS TFR: 35M NAP-OF-EARTH HOLD ON" : "DVEPS TFR: OFF");
    }

    internal void ApplyRemoteTfrNoe(bool on) => state.SetTfrNoe(on);

    private void FixedUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.fixedDeltaTime;
        bool powered = !aircraft.disabled && aircraft.Ignition;
        bool stowed = propulsion != null && propulsion.IsStowedAndStopped;
        bool doorsOpen = ops != null && ops.DoorsOpen;
        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;

        Missile activeIrThreat = FindNearestIrThreat(out float threatDist);
        state.Step(dt, stowed, doorsOpen, gearDown, activeIrThreat != null, powered);

        ApplyLiveRcs();
        ApplyLiveIrAndAudio();
        UpdateDaircmEngagement(activeIrThreat, threatDist, dt);
        UpdateDrfmGhostJammer(powered);

        if (Time.time >= nextLzScanTime)
        {
            nextLzScanTime = Time.time + ScanIntervalSeconds;
            ScanDvepsTerrainAndLz();
        }
    }

    private void ApplyLiveRcs()
    {
        if (aircraft == null) return;
        float baseRcs = aircraft.definition != null ? aircraft.definition.radarSize : Sv78StealthSuiteState.RcsStowedPassive;
        float wantedDelta = state.CurrentRcs - baseRcs;
        float diff = wantedDelta - appliedRcsDelta;
        if (Mathf.Abs(diff) > 0.0005f)
        {
            aircraft.ModifyRCS(diff);
            appliedRcsDelta += diff;
        }
    }

    // AURA-1 IR shelf and Q-Rotor scale the inputs the game reads (JetNozzle IR range, the aircraft's flight sound volume,
    // the turbofan's spool volume) instead of its outputs, so suppression holds whatever order the scripts run in and
    // tracks throttle. Flares are never touched.
    private void ApplyLiveIrAndAudio()
    {
        float irScale = state.CurrentIrScale;
        float volScale = state.CurrentAudioScale;
        for (int i = 0; i < engineNozzles.Length; i++)
        {
            JetNozzle nozzle = engineNozzles[i];
            if (nozzle == null) continue;
            nozzle.IRMin = baseIrMin[i] * irScale;
            nozzle.IRMax = baseIrMax[i] * irScale;
        }
        // shortcut: Aircraft.UpdateAudio leaves its low-exhaust and distant layers out of flightSoundVolume, so Q-Rotor no
        // longer silences the whole roar; scale those sources after UpdateAudio if Q-Rotor sounds too loud from afar.
        aircraft.flightSoundVolume = baseFlightVolume * volScale;
        if (turbofan != null) turbofan.turbineAudioVolume = baseTurbineVolume * volScale;
    }

    private Missile FindNearestIrThreat(out float bestDist)
    {
        bestDist = Sv78StealthSuiteState.DaircmRangeM;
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

    private void UpdateDaircmEngagement(Missile threat, float dist, float dt)
    {
        if (!state.DaircmLasing || threat == null)
        {
            if (qclBeam != null && qclBeam.enabled) qclBeam.enabled = false;
            return;
        }

        // Select upper or lower QCL turret head by threat elevation in aircraft frame
        Vector3 localThreat = transform.InverseTransformPoint(threat.transform.position);
        Transform emitter = localThreat.y >= 0f
            ? (daircmTop != null ? daircmTop : (daircmBot != null ? daircmBot : transform))
            : (daircmBot != null ? daircmBot : (daircmTop != null ? daircmTop : transform));

        if (emitter != transform)
            emitter.rotation = Quaternion.LookRotation((threat.transform.position - emitter.position).normalized, transform.up);

        // Render sleek pulsed violet-magenta Quantum Cascade Laser glint beam
        if (qclBeam != null && !GameManager.IsHeadless)
        {
            qclBeam.enabled = true;
            qclBeam.SetPosition(0, emitter.position);
            qclBeam.SetPosition(1, threat.transform.position);
            float pulse = 0.018f + 0.014f * Mathf.Abs(Mathf.Sin(Time.time * 52f));
            qclBeam.startWidth = pulse;
            qclBeam.endWidth = pulse * 1.4f;
        }

        // Server-authoritative IR seeker dazzle & lock break
        if (!GameAccess.IsServer()) return;
        int id = threat.GetInstanceID();
        laseTimers.TryGetValue(id, out float elapsed);
        elapsed += dt;
        laseTimers[id] = elapsed;

        try
        {
            if (IsIrSeekerMissile(threat, out IRSeeker ir) && ir != null)
            {
                if (GameRefs.NativeCore.IrSeekerDazzleAmount != null)
                {
                    float curDazzle = (float)GameRefs.NativeCore.IrSeekerDazzleAmount.GetValue(ir);
                    float added = Mathf.Lerp(120f, 35f, Mathf.InverseLerp(300f, Sv78StealthSuiteState.DaircmRangeM, dist)) * dt;
                    GameRefs.NativeCore.IrSeekerDazzleAmount.SetValue(ir, curDazzle + added);
                }

                if (elapsed >= Sv78StealthSuiteState.DaircmLaseBreakSeconds)
                {
                    if (GameRefs.NativeCore.IrSeekerIRTarget != null)
                        GameRefs.NativeCore.IrSeekerIRTarget.SetValue(ir, null);
                    if (GameRefs.NativeCore.IrSeekerLoseLock != null)
                        GameRefs.NativeCore.IrSeekerLoseLock.Invoke(ir, null);
                    else
                        threat.SetTarget(null);

                    trackedMissiles.Remove(threat);
                    laseTimers.Remove(id);
                    irDefeatedCount++;
                    if (GameManager.IsLocalAircraft(aircraft))
                        Sv78Control.Say("DAIRCM QCL: IR SEEKER BLINDED", 2.5f);
                }
            }
            else if (elapsed >= Sv78StealthSuiteState.DaircmLaseBreakSeconds)
            {
                threat.SetTarget(null);
                trackedMissiles.Remove(threat);
                laseTimers.Remove(id);
                irDefeatedCount++;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Sv78.DaircmLase", ex);
        }
    }

    private void UpdateDrfmGhostJammer(bool powered)
    {
        if (!powered || state.EffectiveEmcon != Sv78EmconMode.DrfmGhost || jammer == null) return;
        if (Time.time < nextGhostJamPulse) return;
        nextGhostJamPulse = Time.time + 0.65f;
        try
        {
            jammer.Fire();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Sv78.DrfmGhost", ex);
        }
    }

    private void ScanDvepsTerrainAndLz()
    {
        if (aircraft == null) return;
        Vector3 pos = transform.position;

        // 1) Downward 94 GHz mmWave / LiDAR LZ scanner
        if (Physics.Raycast(pos, Vector3.down, out RaycastHit hit, 160f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
        {
            LzClearanceM = Mathf.Max(0f, hit.distance - 2.94f);
            LzSlopeDeg = Vector3.Angle(hit.normal, Vector3.up);
            if (hit.point.y <= Datum.LocalSeaY + 0.5f)
                LzSurface = Sv78LzSurfaceKind.Water;
            else if (hit.collider != null && (hit.collider.GetComponentInParent<Building>() != null || hit.collider.GetComponentInParent<MapBuilding>() != null))
                LzSurface = Sv78LzSurfaceKind.Rooftop;
            else
                LzSurface = Sv78LzSurfaceKind.Land;
        }
        else
        {
            LzClearanceM = aircraft.radarAlt;
            LzSlopeDeg = 0f;
            LzSurface = pos.y - Datum.LocalSeaY <= 160f ? Sv78LzSurfaceKind.Water : Sv78LzSurfaceKind.None;
        }
        LzStatusText = Sv78StealthSuiteState.ClassifyLz(LzSurface, LzClearanceM, LzSlopeDeg);

        // 2) Forward lookahead contour scan for 35 m AGL Nap-of-Earth TFR
        Vector3 horizFwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (horizFwd.sqrMagnitude > 0.01f)
        {
            horizFwd.Normalize();
            Vector3 probeTop = pos + horizFwd * Mathf.Clamp(aircraft.speed * 1.4f, 90f, TfrLookaheadM) + Vector3.up * 3000f;
            float groundY = Datum.LocalSeaY;
            if (Physics.Raycast(probeTop, Vector3.down, out RaycastHit fHit, 3240f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                groundY = Mathf.Max(groundY, fHit.point.y);
            TerrainAheadClearanceM = pos.y - groundY;
        }
        else
        {
            TerrainAheadClearanceM = aircraft.radarAlt;
        }
    }

    private void BuildQclBeamRenderer()
    {
        var go = new GameObject("SV78_DAIRCM_QCL_Beam");
        go.transform.SetParent(transform, false);
        qclBeam = go.AddComponent<LineRenderer>();
        qclBeam.useWorldSpace = true;
        qclBeam.positionCount = 2;
        qclBeam.startWidth = 0.022f;
        qclBeam.endWidth = 0.032f;
        qclBeam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        qclBeam.receiveShadows = false;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader != null)
        {
            qclMaterial = new Material(shader) { name = "SV78_QclLaser" };
            qclMaterial.SetColor(ShaderIds.BaseColor, Color.black);
            qclMaterial.SetColor(ShaderIds.EmissionColor, new Color(2.4f, 0.32f, 2.8f, 1f));
            qclMaterial.EnableKeyword("_EMISSION");
            qclBeam.sharedMaterial = qclMaterial;
        }
        qclBeam.enabled = false;
    }
}
