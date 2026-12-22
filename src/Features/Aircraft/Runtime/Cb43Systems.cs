using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Strategic standoff bomber tactical systems suite for CB-43 «Petrel»:
///  1. Dynamic Low-Observable RCS modulation via Unit.ModifyRCS (0.22 m^2 swept LO -> 0.42 m^2 unswept -> 1.35 m^2 bay/ramp bloom -> +0.45 m^2 gear).
///  2. Adaptive 3-Stream propulsion fuel-burn & dorsal Inconel trough film-cooled IR thermal scaling (AUTO / ECO CRZ / DASH).
///  3. Strategic AN/AAQ-45 DIRCM (IR-seeker missiles only within 1,600 m; capacitor-limited QCL beam; ARH/SARH threats require ECM & sweep tactics).
///  4. Dynamic warm-white bay interior floodlights (auto-illuminate Bays 1, 2 & 3 when doors or Bay 3 ramp open; zero GPU cost when shut).
///  5. Tactical pre-open weapon bays & manual Bay 3 ramp hold toggles wired into the C flight menu and live cockpit MFDs.
/// </summary>
internal sealed class Cb43Systems : MonoBehaviour
{
    private const float BayHoldRefreshSeconds = 0.75f;
    private const float BayHoldPulseDuration = 2.4f;

    private static readonly string[] EngineModeLabels = { "AUTO", "ECO CRZ", "DASH" };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform dircmDorsal;
    [SerializeField] private Transform dircmVentral;
    [SerializeField] private Light bay1Light;
    [SerializeField] private Light bay2Light;
    [SerializeField] private Light bay3Light;

    private readonly List<Missile> trackedMissiles = new List<Missile>(8);
    private readonly Dictionary<int, float> laseTimers = new Dictionary<int, float>(8);

    private SwingWingController swingController;
    private Cb43SkywellBay skywellBay;
    private Turbofan[] engines = Array.Empty<Turbofan>();
    private float[] baseFuelMin = Array.Empty<float>();
    private float[] baseFuelMax = Array.Empty<float>();
    private JetNozzle[] nozzles = Array.Empty<JetNozzle>();
    private float[] baseIrMin = Array.Empty<float>();
    private float[] baseIrMax = Array.Empty<float>();
    private BayDoor[] bay1Doors = Array.Empty<BayDoor>();
    private BayDoor[] bay2Doors = Array.Empty<BayDoor>();
    private BayDoor[] bay3Doors = Array.Empty<BayDoor>();
    private readonly float[] engineThrust01 = new float[Cb43Domain.EngineCount];

    private Cb43EngineMode engineMode = Cb43EngineMode.Auto;
    private Cb43PropulsionState propState = new Cb43PropulsionState(Cb43Domain.EcoFuelScale, Cb43Domain.EcoIrScale, false, "3-STRM ECO");
    private Cb43DircmState dircmState = new Cb43DircmState(1f, false, false, "DIRCM RDY");
    private bool dircmEnabled = true;
    private bool preOpenBays;
    private bool rampHeld;
    private float nextBayHoldPulse;
    private float appliedRcsDelta;
    private float liveRcs = Cb43Domain.RcsUnsweptClean;
    private float sweepAngleDeg = Cb43Domain.WingSweepMinDeg;
    private float sweepFraction;
    private float balancedSweepDeg = Cb43Domain.WingSweepMinDeg;
    private bool bay1Open;
    private bool bay2Open;
    private bool bay3Open;
    private bool rampOpen;
    private int dircmDefeatedCount;
    private LineRenderer qclBeam;
    private Material qclMaterial;
    private bool subscribedMissiles;
    private float lastAppliedFuelScale = -1f;
    private float lastAppliedIrScale = -1f;

    internal Aircraft Owner => aircraft;
    internal Cb43EngineMode EngineMode => engineMode;
    internal string EngineModeLabel => EngineModeLabels[(int)engineMode];
    internal string PropulsionRegime => propState.RegimeLabel;
    internal float FuelBurnScale => propState.FuelBurnScale;
    internal float IrScale => propState.IrScale;
    internal float LiveRcs => liveRcs;
    internal float SweepAngleDeg => sweepAngleDeg;
    internal float SweepFraction => sweepFraction;
    internal bool Bay1Open => bay1Open;
    internal bool Bay2Open => bay2Open;
    internal bool Bay3Open => bay3Open;
    internal bool AnyBayOpen => bay1Open || bay2Open || bay3Open;
    internal bool RampOpen => rampOpen;
    internal bool PreOpenBays => preOpenBays;
    internal bool RampHeld => rampHeld;
    internal bool DircmEnabled => dircmEnabled;
    internal float DircmCharge01 => dircmState.Charge01;
    internal bool DircmOverheated => dircmState.Overheated;
    internal bool DircmLasing => dircmState.Lasing;
    internal string DircmStatusLabel => dircmState.StatusLabel;
    internal int DircmDefeatedCount => dircmDefeatedCount;
    internal float[] EngineThrust01 => engineThrust01;

    internal static string FormatEngineMode(Cb43EngineMode mode) => EngineModeLabels[(int)mode];

    internal void Bind(Aircraft owner, Dictionary<string, Transform> nodes)
    {
        aircraft = owner;
        if (nodes == null) return;
        nodes.TryGetValue("Scanner", out dircmDorsal);
        nodes.TryGetValue("EOTS_Sensor", out dircmVentral);

        bay1Light = CreateBayFloodLight("CB43_Bay1_Flood", nodes, "Hardpoint_Bay1", new Vector3(0f, -0.75f, 0f), owner);
        bay2Light = CreateBayFloodLight("CB43_Bay2_Flood", nodes, "Hardpoint_Bay2", new Vector3(0f, -0.75f, 0f), owner);
        bay3Light = CreateBayFloodLight("CB43_Bay3_Flood", nodes, "Hardpoint_Bay3", new Vector3(0f, -0.95f, 0f), owner);
    }

    internal void SetEngineMode(Cb43EngineMode mode, bool announce = true)
    {
        if (engineMode == mode) return;
        engineMode = mode;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Say("CB-43 3-STREAM ENGINE: " + EngineModeLabels[(int)mode]);
        Cb43Net.SendIntent(aircraft, Cb43Net.EngineModeAction, (byte)mode);
    }

    internal void CycleEngineMode() => SetEngineMode((Cb43EngineMode)(((int)engineMode + 1) % EngineModeLabels.Length));

    internal void TogglePreOpenBays(bool announce = true)
    {
        preOpenBays = !preOpenBays;
        nextBayHoldPulse = 0f;
        if (preOpenBays) PulseAllBayDoors();
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Say(preOpenBays ? "CB-43 WEAPON BAYS: PRE-OPENED (RCS BLOOM)" : "CB-43 WEAPON BAYS: AUTO-SEAL LO");
        Cb43Net.SendIntent(aircraft, Cb43Net.PreOpenBaysAction, (byte)(preOpenBays ? 1 : 0));
    }

    internal void ToggleRampHold(bool announce = true)
    {
        rampHeld = !rampHeld;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Say(rampHeld ? "CB-43 BAY 3 RAMP: LOWERED" : "CB-43 BAY 3 RAMP: AUTO");
        Cb43Net.SendIntent(aircraft, Cb43Net.RampHeldAction, (byte)(rampHeld ? 1 : 0));
    }

    internal void ToggleDircm(bool announce = true)
    {
        dircmEnabled = !dircmEnabled;
        if (announce && GameManager.IsLocalAircraft(aircraft))
            Say(dircmEnabled ? "CB-43 AN/AAQ-45 DIRCM: ACTIVE" : "CB-43 AN/AAQ-45 DIRCM: STANDBY");
        Cb43Net.SendIntent(aircraft, Cb43Net.DircmAction, (byte)(dircmEnabled ? 1 : 0));
    }

    internal void ApplyAuthoritativeEngineMode(Cb43EngineMode mode) => engineMode = mode;

    internal void ApplyAuthoritativePreOpenBays(bool open)
    {
        bool openingNow = open && !preOpenBays;
        preOpenBays = open;
        if (openingNow)
        {
            nextBayHoldPulse = 0f;
            PulseAllBayDoors();
        }
    }

    internal void ApplyAuthoritativeRampHeld(bool held) => rampHeld = held;

    internal void ApplyAuthoritativeDircm(bool enabled) => dircmEnabled = enabled;

    internal void ApplyRemoteState(Cb43EngineMode mode, bool preOpen, bool ramp, bool dircm)
    {
        engineMode = mode;
        bool openingNow = preOpen && !preOpenBays;
        preOpenBays = preOpen;
        if (openingNow)
        {
            nextBayHoldPulse = 0f;
            PulseAllBayDoors();
        }
        rampHeld = ramp;
        dircmEnabled = dircm;
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        swingController = GetComponentInChildren<SwingWingController>(true);
        skywellBay = GetComponent<Cb43SkywellBay>();
        CacheEnginesAndNozzles();
        CacheBayDoors();
        BuildQclBeamRenderer();
    }

    private void OnEnable()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (!Cb43Net.Active.Contains(this)) Cb43Net.Active.Add(this);
        if (aircraft != null && !subscribedMissiles)
        {
            aircraft.onRegisterMissile += OnMissileRegistered;
            aircraft.onDeregisterMissile += OnMissileDeregistered;
            subscribedMissiles = true;
        }
    }

    private void OnDisable()
    {
        Cb43Net.Active.Remove(this);
        if (subscribedMissiles && aircraft != null)
        {
            aircraft.onRegisterMissile -= OnMissileRegistered;
            aircraft.onDeregisterMissile -= OnMissileDeregistered;
        }
        subscribedMissiles = false;
        ResetRcsDelta();
        SetLightEnabled(bay1Light, false);
        SetLightEnabled(bay2Light, false);
        SetLightEnabled(bay3Light, false);
        if (qclBeam != null) qclBeam.enabled = false;
        trackedMissiles.Clear();
        laseTimers.Clear();
    }

    private void OnDestroy()
    {
        ResetRcsDelta();
        if (qclMaterial != null)
        {
            Destroy(qclMaterial);
            qclMaterial = null;
        }
        if (qclBeam != null)
        {
            Destroy(qclBeam.gameObject);
            qclBeam = null;
        }
    }

    private void OnMissileRegistered(Missile m)
    {
        if (m == null || trackedMissiles.Contains(m)) return;
        trackedMissiles.Add(m);
    }

    private void OnMissileDeregistered(Missile m)
    {
        if (m == null) return;
        trackedMissiles.Remove(m);
        laseTimers.Remove(m.GetInstanceID());
    }

    private void FixedUpdate()
    {
        if (aircraft == null) return;
        float dt = Time.fixedDeltaTime;
        bool powered = !aircraft.disabled && aircraft.Ignition;

        if (preOpenBays && powered && Time.time >= nextBayHoldPulse)
        {
            nextBayHoldPulse = Time.time + BayHoldRefreshSeconds;
            PulseAllBayDoors();
        }

        UpdateBayStatesAndLights(powered);
        UpdateSweepAndDynamicRcs();
        UpdateAdaptivePropulsion(powered);

        float threatDist = Cb43Domain.DircmRangeM;
        Missile irThreat = powered && dircmEnabled ? FindNearestIrThreat(out threatDist) : null;
        dircmState = Cb43Domain.StepDircm(dircmState.Charge01, dircmState.Overheated, dircmEnabled, irThreat != null, powered, dt);
        UpdateDircmEngagement(irThreat, threatDist, dt);
    }

    private void UpdateBayStatesAndLights(bool powered)
    {
        bay1Open = AnyDoorOpen(bay1Doors);
        bay2Open = AnyDoorOpen(bay2Doors);
        bay3Open = AnyDoorOpen(bay3Doors);
        rampOpen = skywellBay != null && skywellBay.IsOpen;

        bool canLight = powered && !Application.isBatchMode && !GameManager.IsHeadless;
        SetLightEnabled(bay1Light, canLight && bay1Open);
        SetLightEnabled(bay2Light, canLight && bay2Open);
        SetLightEnabled(bay3Light, canLight && (bay3Open || rampOpen));
    }

    private void UpdateSweepAndDynamicRcs()
    {
        sweepAngleDeg = swingController != null ? swingController.GetWingAngle() : Cb43Domain.WingSweepMinDeg;
        sweepFraction = Mathf.Clamp01((sweepAngleDeg - Cb43Domain.WingSweepMinDeg) / Cb43Domain.WingSweepDeltaDeg);
        if (aircraft.simplePhysics && Mathf.Abs(sweepAngleDeg - balancedSweepDeg) > 4f)
        {
            balancedSweepDeg = sweepAngleDeg;
            aircraft.RecalcInertiaTensor();           // the wings are 15 % of the mass, and a merged body keeps the centre it was given
        }

        bool gearDown = aircraft.gearDeployed || aircraft.gearState == LandingGear.GearState.LockedExtended;
        float targetRcs = Cb43Domain.ComputeLiveRcs(sweepFraction, AnyBayOpen, rampOpen, gearDown);
        float baseRcs = aircraft.definition != null ? aircraft.definition.radarSize : Cb43Domain.RcsUnsweptClean;
        float wantedDelta = targetRcs - baseRcs;
        float diff = wantedDelta - appliedRcsDelta;
        if (Mathf.Abs(diff) > 0.0005f)
        {
            aircraft.ModifyRCS(diff);
            appliedRcsDelta += diff;
        }
        liveRcs = targetRcs;
    }

    private void UpdateAdaptivePropulsion(bool powered)
    {
        ControlInputs inp = aircraft.GetInputs();
        float throttle = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        float mach = aircraft.speed / 340.29f;
        propState = Cb43Domain.ComputeAdaptivePropulsion(engineMode, throttle, mach, sweepFraction);

        bool fuelScaleChanged = Mathf.Abs(propState.FuelBurnScale - lastAppliedFuelScale) > 0.0005f;
        if (fuelScaleChanged) lastAppliedFuelScale = propState.FuelBurnScale;

        for (int i = 0; i < engines.Length; i++)
        {
            Turbofan fan = engines[i];
            if (fan == null) continue;
            if (fuelScaleChanged)
            {
                fan.fuelConsumptionMin = baseFuelMin[i] * propState.FuelBurnScale;
                fan.fuelConsumptionMax = baseFuelMax[i] * propState.FuelBurnScale;
            }
            if (i < engineThrust01.Length)
                engineThrust01[i] = powered && fan.enabled && fan.gameObject.activeInHierarchy ? Mathf.Clamp01(fan.GetThrustRatio()) : 0f;
        }

        if (Mathf.Abs(propState.IrScale - lastAppliedIrScale) > 0.0005f)
        {
            lastAppliedIrScale = propState.IrScale;
            for (int i = 0; i < nozzles.Length; i++)
            {
                JetNozzle jn = nozzles[i];
                if (jn == null) continue;
                jn.IRMin = baseIrMin[i] * propState.IrScale;
                jn.IRMax = baseIrMax[i] * propState.IrScale;
            }
        }
    }

    private Missile FindNearestIrThreat(out float bestDist)
    {
        bestDist = Cb43Domain.DircmRangeM;
        Missile best = null;
        Vector3 selfPos = transform.position;
        for (int i = trackedMissiles.Count - 1; i >= 0; i--)
        {
            Missile m = trackedMissiles[i];
            if (m == null || m.disabled || !m.gameObject.activeInHierarchy)
            {
                trackedMissiles.RemoveAt(i);
                continue;
            }
            if (!IsIrSeekerMissile(m, out _)) continue;
            float dist = Vector3.Distance(selfPos, m.transform.position);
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
        if (!dircmState.Lasing || threat == null)
        {
            if (qclBeam != null && qclBeam.enabled) qclBeam.enabled = false;
            return;
        }

        Vector3 localThreat = transform.InverseTransformPoint(threat.transform.position);
        Transform emitter = localThreat.y >= 0f
            ? (dircmDorsal != null ? dircmDorsal : transform)
            : (dircmVentral != null ? dircmVentral : transform);

        if (qclBeam != null && !Application.isBatchMode && !GameManager.IsHeadless)
        {
            qclBeam.enabled = true;
            qclBeam.SetPosition(0, emitter.position);
            qclBeam.SetPosition(1, threat.transform.position);
            float pulse = 0.020f + 0.014f * Mathf.Abs(Mathf.Sin(Time.time * 54f));
            qclBeam.startWidth = pulse;
            qclBeam.endWidth = pulse * 1.4f;
        }

        int id = threat.GetInstanceID();
        laseTimers.TryGetValue(id, out float elapsed);
        elapsed += dt;
        laseTimers[id] = elapsed;

        // IRSeeker.Seek() runs on whichever peer owns the missile's LocalSim (host for AI/host-fired missiles, or the
        // remote firing client for client-fired IR missiles), so dazzle & LoseLock must run on LocalSim as well as server.
        bool simulatesMissile = threat.LocalSim || GameAccess.IsServer();
        try
        {
            if (IsIrSeekerMissile(threat, out IRSeeker ir) && ir != null)
            {
                if (simulatesMissile && GameRefs.NativeCore.IrSeekerDazzleAmount != null)
                {
                    float cur = (float)GameRefs.NativeCore.IrSeekerDazzleAmount.GetValue(ir);
                    float added = Mathf.Lerp(115f, 32f, Mathf.InverseLerp(300f, Cb43Domain.DircmRangeM, dist)) * dt;
                    GameRefs.NativeCore.IrSeekerDazzleAmount.SetValue(ir, cur + added);
                }

                if (elapsed >= Cb43Domain.DircmLaseBreakSeconds)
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
                    dircmDefeatedCount++;
                    if (GameManager.IsLocalAircraft(aircraft))
                        Say("CB-43 DIRCM: IR SEEKER BLINDED");
                }
            }
            else if (elapsed >= Cb43Domain.DircmLaseBreakSeconds)
            {
                if (simulatesMissile)
                    threat.SetTarget(null);
                trackedMissiles.Remove(threat);
                laseTimers.Remove(id);
                dircmDefeatedCount++;
                if (GameManager.IsLocalAircraft(aircraft))
                    Say("CB-43 DIRCM: IR SEEKER BLINDED");
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("Cb43.DircmLase", ex);
        }
    }

    private void PulseAllBayDoors()
    {
        PulseGroup(bay1Doors);
        PulseGroup(bay2Doors);
        PulseGroup(bay3Doors);
    }

    private static void PulseGroup(BayDoor[] doors)
    {
        if (doors == null) return;
        for (int i = 0; i < doors.Length; i++)
            if (doors[i] != null) doors[i].OpenDoor(BayHoldPulseDuration);
    }

    private static bool AnyDoorOpen(BayDoor[] doors)
    {
        if (doors == null) return false;
        for (int i = 0; i < doors.Length; i++)
            if (doors[i] != null && (doors[i].IsOpen() || doors[i].enabled)) return true;
        return false;
    }

    private void CacheEnginesAndNozzles()
    {
        Turbofan[] found = GetComponentsInChildren<Turbofan>(true);
        Array.Sort(found, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
        engines = found;
        baseFuelMin = new float[engines.Length];
        baseFuelMax = new float[engines.Length];
        var nozList = new List<JetNozzle>(engines.Length);

        for (int i = 0; i < engines.Length; i++)
        {
            Turbofan fan = engines[i];
            if (fan == null) continue;
            baseFuelMin[i] = GameRefs.AircraftRefs.TurbofanFuelMin?.GetValue(fan) is float fMin ? fMin : 0.35f;
            baseFuelMax[i] = GameRefs.AircraftRefs.TurbofanFuelMax?.GetValue(fan) is float fMax ? fMax : 2.85f;
            if (GameRefs.AircraftRefs.TurbofanNozzles?.GetValue(fan) is JetNozzle[] arr)
            {
                for (int n = 0; n < arr.Length; n++)
                    if (arr[n] != null && !nozList.Contains(arr[n])) nozList.Add(arr[n]);
            }
        }

        nozzles = nozList.ToArray();
        baseIrMin = new float[nozzles.Length];
        baseIrMax = new float[nozzles.Length];
        for (int i = 0; i < nozzles.Length; i++)
        {
            baseIrMin[i] = nozzles[i].IRMin;
            baseIrMax[i] = nozzles[i].IRMax;
        }
    }

    private void CacheBayDoors()
    {
        var b1 = new List<BayDoor>(2);
        var b2 = new List<BayDoor>(2);
        var b3 = new List<BayDoor>(2);
        foreach (BayDoor d in GetComponentsInChildren<BayDoor>(true))
        {
            if (d == null) continue;
            string n = d.name;
            if (n.StartsWith("BayDoor_1", StringComparison.Ordinal)) b1.Add(d);
            else if (n.StartsWith("BayDoor_2", StringComparison.Ordinal)) b2.Add(d);
            else if (n.StartsWith("BayDoor_3", StringComparison.Ordinal)) b3.Add(d);
        }
        bay1Doors = b1.ToArray();
        bay2Doors = b2.ToArray();
        bay3Doors = b3.ToArray();
    }

    private void BuildQclBeamRenderer()
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        var go = new GameObject("CB43_DIRCM_Beam");
        go.transform.SetParent(transform, false);
        qclBeam = go.AddComponent<LineRenderer>();
        qclBeam.useWorldSpace = true;
        qclBeam.positionCount = 2;
        qclBeam.numCapVertices = 4;
        qclBeam.shadowCastingMode = ShadowCastingMode.Off;
        qclBeam.receiveShadows = false;
        qclBeam.enabled = false;

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Sprites/Default");
        if (unlit != null)
        {
            qclMaterial = new Material(unlit) { name = "CB43_DIRCM_BeamMat" };
            qclMaterial.SetColor(ShaderIds.BaseColor, new Color(0.70f, 0.85f, 1.00f, 0.92f));
            qclMaterial.SetColor(ShaderIds.Color, new Color(0.70f, 0.85f, 1.00f, 0.92f));
            qclBeam.sharedMaterial = qclMaterial;
        }
    }

    private static Light CreateBayFloodLight(
        string name,
        Dictionary<string, Transform> nodes,
        string anchorKey,
        Vector3 localOffset,
        Aircraft owner)
    {
        Transform anchor = nodes != null && nodes.TryGetValue(anchorKey, out Transform t) && t != null
            ? t
            : owner.transform;
        var go = new GameObject(name);
        go.transform.SetParent(anchor, false);
        go.transform.localPosition = localOffset;
        Light light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1.00f, 0.96f, 0.88f, 1f);
        light.intensity = 3.2f;
        light.range = 6.2f;
        light.shadows = LightShadows.None;
        light.enabled = false;
        return light;
    }

    private static void SetLightEnabled(Light light, bool on)
    {
        if (light != null && light.enabled != on) light.enabled = on;
    }

    private void ResetRcsDelta()
    {
        if (aircraft != null && Mathf.Abs(appliedRcsDelta) > 0.0005f)
        {
            aircraft.ModifyRCS(-appliedRcsDelta);
            appliedRcsDelta = 0f;
        }
    }

    private static void Say(string text)
    {
        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        if (report != null) report.ReportText(text, 2.5f);
    }
}
