using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Runtime stealth, strake-aeroelastic protection, EW jamming tracker, and AFRL SHiELD 150 kW
/// directed-energy missile defense turret for HX-42 «Lingfeng»:
///  - Dynamic VLO RCS modulation via additive Unit.ModifyRCS (0.0008 clean -> 0.0120 open bays/vanes -> 0.0250 Beast).
///  - Strake damage aeroelastic clamp monitoring BS_HX42_Strake_L/R HP &amp; detachment.
///  - EW jamming subscription on Aircraft.onJam driving COFFIN XVS-8K interference.
///  - AFRL SHiELD (LANCE + STRAFE) 150 kW dorsal adaptive-optics laser turret intercepting closing hostile missiles within 2,200 m.
/// </summary>
internal sealed class Hx42Systems : MonoBehaviour
{
    private const float ScanIntervalSec = 0.08f;
    private const float DamageTickSec = 0.10f;
    private const float TurretSlewDegPerSec = 360f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private AeroPart strakeL;
    [SerializeField] private AeroPart strakeR;
    [SerializeField] private Transform shieldTurret;
    [SerializeField] private Transform shieldAperture;

    private Hx42Propulsion propulsion;
    private Hx42WeaponState weaponState;

    private float appliedRcsDelta;
    private float liveRcs = Hx42Domain.RcsClean;
    private Hx42StrakeClampState strakeClamp = new Hx42StrakeClampState(false, false, Hx42Domain.SeaLevelVmoMps, Hx42Domain.AircraftGLimit, "STRAKES NOMINAL");
    private bool reportedStrakeClamp;
    private bool reportedStrakeSevere;

    private Hx42EwJamState ewState = new Hx42EwJamState(0f, 0f, Hx42CoffinFeedState.Normal, "XVS-8K LINK OK");
    private float pendingIncomingJam;
    private float manualJamOverride = -1f;
    private bool subscribedOnJam;

    // AFRL SHiELD 150 kW Directed-Energy Self-Defense Laser state & visuals
    private Hx42ShieldLaserState shieldState = new Hx42ShieldLaserState(1f, false, false, "SHIELD RDY");
    private Quaternion turretRestRot = Quaternion.identity;
    private Missile trackedMissile;
    private float nextThreatScan;
    private float nextLaserDamageTick;
    private float testPulseTimer;
    private int shieldIntercepts;
    private LineRenderer beamLine;
    private Material ownedBeamMat;

    public float LiveRcs => liveRcs;
    public Hx42StrakeClampState StrakeClamp => strakeClamp;
    public float Jam01 => manualJamOverride >= 0f ? manualJamOverride : ewState.Jam01;
    public float ShieldCharge01 => shieldState.Charge01;
    public bool ShieldFiring => shieldState.Firing || testPulseTimer > 0f;
    public bool ShieldOverheated => shieldState.Overheated;
    public string ShieldStatusLabel => testPulseTimer > 0f ? "HEL TEST" : shieldState.StatusLabel;
    public int ShieldInterceptCount => shieldIntercepts;

    public Hx42CoffinFeedState FeedState
    {
        get
        {
            float j = Jam01;
            if (j >= Hx42Domain.EwOpticalFallbackThreshold) return Hx42CoffinFeedState.OpticalFallback;
            if (j >= Hx42Domain.EwDegradedThreshold) return Hx42CoffinFeedState.Degraded;
            return Hx42CoffinFeedState.Normal;
        }
    }
    public string FeedStatusLabel => FeedState switch
    {
        Hx42CoffinFeedState.OpticalFallback => "OPTICAL FALLBACK",
        Hx42CoffinFeedState.Degraded => "EW INTERFERENCE",
        _ => "XVS-8K LINK OK",
    };

    internal void Bind(Aircraft owner, AeroPart leftStrake, AeroPart rightStrake, Transform turret = null, Transform aperture = null)
    {
        aircraft = owner;
        strakeL = leftStrake;
        strakeR = rightStrake;
        shieldTurret = turret;
        shieldAperture = aperture;
    }

    public void SetJammingOverride(float intensity)
    {
        manualJamOverride = intensity < 0f ? -1f : Mathf.Clamp01(intensity);
    }

    // Public diagnostic trigger matched by SimHooks / Hx42Automation to verify SHiELD beam alignment & VFX on demand.
    public void TriggerShieldTestPulse(float seconds)
    {
        testPulseTimer = Mathf.Clamp(seconds, 0f, 5f);
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<Hx42Propulsion>();
        weaponState = GetComponent<Hx42WeaponState>();
        if (shieldTurret != null) turretRestRot = shieldTurret.localRotation;
    }

    private void OnEnable()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft != null && !subscribedOnJam)
        {
            aircraft.onJam += HandleOnJam;
            subscribedOnJam = true;
        }
    }

    private void OnDisable()
    {
        UnsubscribeOnJam();
        ResetRcsDelta();
        if (beamLine != null) beamLine.enabled = false;
    }

    private void OnDestroy()
    {
        UnsubscribeOnJam();
        ResetRcsDelta();
        if (ownedBeamMat != null)
        {
            Destroy(ownedBeamMat);
            ownedBeamMat = null;
        }
        if (beamLine != null)
        {
            Destroy(beamLine.gameObject);
            beamLine = null;
        }
    }

    private void UnsubscribeOnJam()
    {
        if (subscribedOnJam && aircraft != null)
            aircraft.onJam -= HandleOnJam;
        subscribedOnJam = false;
    }

    private void HandleOnJam(Unit.JamEventArgs args)
    {
        if (args.jamAmount > pendingIncomingJam)
            pendingIncomingJam = args.jamAmount;
    }

    private bool componentsResolved;

    private void Update()
    {
        if (aircraft == null) return;
        if (!componentsResolved)
        {
            componentsResolved = true;
            if (propulsion == null) propulsion = GetComponent<Hx42Propulsion>();
            if (weaponState == null) weaponState = GetComponent<Hx42WeaponState>();
        }

        float dt = Time.deltaTime;
        UpdateDynamicRcs();
        UpdateStrakeClamp();
        UpdateEwJamming(dt);
        UpdateShieldLaser(dt);
    }

    private void UpdateShieldLaser(float dt)
    {
        bool operational = !aircraft.disabled && aircraft.Ignition;
        if (!operational)
        {
            trackedMissile = null;
            testPulseTimer = 0f;
            if (beamLine != null) beamLine.enabled = false;
            shieldState = Hx42Domain.StepShieldLaser(shieldState.Charge01, shieldState.Overheated, false, 0f, dt);
            return;
        }

        if (testPulseTimer > 0f) testPulseTimer = Mathf.Max(0f, testPulseTimer - dt);

        if (Time.time >= nextThreatScan)
        {
            nextThreatScan = Time.time + ScanIntervalSec;
            trackedMissile = FindNearestClosingHostileMissile();
        }
        else if (trackedMissile != null && (trackedMissile.disabled || !IsMissileThreatValid(trackedMissile)))
        {
            trackedMissile = null;
        }

        bool hasThreat = trackedMissile != null;
        ControlInputs inp = aircraft.GetInputs();
        float mhdPower = inp != null ? Mathf.Clamp01(0.35f + 0.65f * inp.throttle) : 0.6f;
        shieldState = Hx42Domain.StepShieldLaser(shieldState.Charge01, shieldState.Overheated, hasThreat, mhdPower, dt);

        Vector3 beamOrigin = shieldAperture != null ? shieldAperture.position
            : (shieldTurret != null ? shieldTurret.position + aircraft.transform.up * 0.08f : aircraft.transform.position + aircraft.transform.up * 0.65f);

        if (hasThreat && shieldTurret != null)
        {
            Vector3 localDir = aircraft.transform.InverseTransformDirection(trackedMissile.transform.position - beamOrigin);
            float azDeg = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            Quaternion targetRot = turretRestRot * Quaternion.Euler(0f, azDeg, 0f);
            shieldTurret.localRotation = Quaternion.RotateTowards(shieldTurret.localRotation, targetRot, TurretSlewDegPerSec * dt);
        }
        else if (shieldTurret != null)
        {
            shieldTurret.localRotation = Quaternion.RotateTowards(shieldTurret.localRotation, turretRestRot, 90f * dt);
        }

        bool drawBeam = (shieldState.Firing && hasThreat) || testPulseTimer > 0f;
        if (drawBeam)
        {
            Vector3 beamEnd = hasThreat
                ? trackedMissile.transform.position
                : beamOrigin + (shieldTurret != null ? shieldTurret.forward : aircraft.transform.forward) * 180f + aircraft.transform.up * 42f;
            RenderLaserBeam(beamOrigin, beamEnd);

            if (hasThreat && shieldState.Firing && aircraft.IsServer && Time.time >= nextLaserDamageTick)
            {
                nextLaserDamageTick = Time.time + DamageTickSec;
                bool wasDisabled = trackedMissile.disabled;
                trackedMissile.TakeDamage(
                    pierceDamage: 0f,
                    blastDamage: Hx42Domain.ShieldBlastDamagePerSec * DamageTickSec,
                    amountAffected: 1f,
                    fireDamage: Hx42Domain.ShieldFireDamagePerSec * DamageTickSec,
                    impactDamage: 0f,
                    dealerID: aircraft.persistentID);
                if (!wasDisabled && trackedMissile.disabled)
                {
                    shieldIntercepts++;
                    NotifyPilot("SHiELD 150KW: MISSILE INTERCEPTED");
                    trackedMissile = null;
                }
            }
        }
        else if (beamLine != null && beamLine.enabled)
        {
            beamLine.enabled = false;
        }
    }

    private Missile FindNearestClosingHostileMissile()
    {
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null || units.Count == 0) return null;

        Missile best = null;
        float bestDistSq = Hx42Domain.ShieldMaxRangeM * Hx42Domain.ShieldMaxRangeM;
        Vector3 selfPos = aircraft.transform.position;

        for (int i = 0; i < units.Count; i++)
        {
            Unit u = units[i];
            if (u == null || u.disabled || !(u is Missile m)) continue;
            if (!IsMissileThreatValid(m)) continue;
            float dSq = (m.transform.position - selfPos).sqrMagnitude;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = m;
            }
        }
        return best;
    }

    private bool IsMissileThreatValid(Missile m)
    {
        if (m == null || m.disabled) return false;
        if (aircraft.NetworkHQ != null && m.NetworkHQ == aircraft.NetworkHQ) return false;

        Vector3 toSelf = aircraft.transform.position - m.transform.position;
        float distSq = toSelf.sqrMagnitude;
        if (distSq > Hx42Domain.ShieldMaxRangeM * Hx42Domain.ShieldMaxRangeM || distSq < 4f) return false;

        // Upper-hemisphere + horizon field of fire (never fires downward through own airframe).
        Vector3 localDir = aircraft.transform.InverseTransformDirection(-toSelf);
        if (localDir.y < -0.22f * Mathf.Sqrt(distSq)) return false;

        bool aimedAtSelf = m.targetID.IsValid && m.targetID == aircraft.persistentID;
        if (aimedAtSelf) return true;

        // Also intercept nearby hostile missiles closing fast toward our nose/wingmen (< 950 m, > 40 m/s closure).
        if (distSq > 950f * 950f || m.rb == null) return false;
        Vector3 selfVel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        float closing = Vector3.Dot(m.rb.linearVelocity - selfVel, toSelf.normalized);
        return closing > 40f;
    }

    private void RenderLaserBeam(Vector3 start, Vector3 end)
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        if (beamLine == null)
        {
            var go = new GameObject("HX42_SHiELD_Beam");
            go.transform.SetParent(transform, false);
            beamLine = go.AddComponent<LineRenderer>();
            beamLine.useWorldSpace = true;
            beamLine.positionCount = 2;
            beamLine.numCapVertices = 4;
            beamLine.shadowCastingMode = ShadowCastingMode.Off;
            beamLine.receiveShadows = false;
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null) unlit = Shader.Find("Sprites/Default");
            if (unlit != null)
            {
                ownedBeamMat = new Material(unlit) { name = "HX42_SHiELD_BeamMat" };
                ownedBeamMat.SetColor(ShaderIds.BaseColor, new Color(0.55f, 0.96f, 1.00f, 1f));
                ownedBeamMat.SetColor(ShaderIds.Color, new Color(0.55f, 0.96f, 1.00f, 1f));
                beamLine.sharedMaterial = ownedBeamMat;
            }
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(0.88f, 0.98f, 1.00f), 0f), new GradientColorKey(new Color(0.24f, 0.88f, 1.00f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.88f, 1f) });
            beamLine.colorGradient = grad;
        }
        float flicker = 0.048f + 0.018f * Mathf.Sin(Time.time * 95f);
        beamLine.startWidth = flicker;
        beamLine.endWidth = flicker * 0.55f;
        beamLine.SetPosition(0, start);
        beamLine.SetPosition(1, end);
        beamLine.enabled = true;
    }

    private void UpdateDynamicRcs()
    {
        bool baysOpen = weaponState != null && weaponState.AnyBayOpen;
        bool vanesOpen = propulsion != null && propulsion.VanesOpen;
        bool externalPylons = weaponState != null && weaponState.ExternalPylonsLoaded;

        float targetRcs = Hx42Domain.EvaluateDynamicRcs(baysOpen, vanesOpen, externalPylons);
        float desiredDelta = targetRcs - Hx42Domain.RcsClean;
        float diff = desiredDelta - appliedRcsDelta;
        if (Mathf.Abs(diff) > 1e-5f)
        {
            aircraft.ModifyRCS(diff);
            appliedRcsDelta = desiredDelta;
        }
        liveRcs = targetRcs;
    }

    private void ResetRcsDelta()
    {
        if (aircraft != null && Mathf.Abs(appliedRcsDelta) > 1e-5f)
        {
            aircraft.ModifyRCS(-appliedRcsDelta);
            appliedRcsDelta = 0f;
        }
    }

    private void UpdateStrakeClamp()
    {
        float lHp = strakeL != null ? strakeL.hitPoints : 100f;
        bool lDet = strakeL != null && strakeL.IsDetached();
        float rHp = strakeR != null ? strakeR.hitPoints : 100f;
        bool rDet = strakeR != null && strakeR.IsDetached();

        strakeClamp = Hx42Domain.EvaluateStrakeClamp(lHp, lDet, rHp, rDet);

        if (strakeClamp.Clamped && !reportedStrakeClamp)
        {
            reportedStrakeClamp = true;
            NotifyPilot(strakeClamp.StatusText);
        }
        else if (strakeClamp.Severe && !reportedStrakeSevere)
        {
            reportedStrakeSevere = true;
            NotifyPilot(strakeClamp.StatusText);
        }
        else if (!strakeClamp.Clamped)
        {
            reportedStrakeClamp = false;
            reportedStrakeSevere = false;
        }
    }

    private void UpdateEwJamming(float dt)
    {
        float incoming = pendingIncomingJam;
        pendingIncomingJam = 0f;
        ewState = Hx42Domain.StepEwJamming(ewState.Jam01, ewState.HoldTimer, incoming, dt);
    }

    private void NotifyPilot(string message)
    {
        if (aircraft == null || !GameManager.IsLocalAircraft(aircraft)) return;
        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        if (report != null) report.ReportText("HX-42: " + message, 4.5f);
    }
}
