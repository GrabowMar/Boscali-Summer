using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Playable &amp; AI mega-tiltrotor fly-by-wire controller for the 950 t HC-90 Albatross:
/// vertical hover (0 deg) &lt;-&gt; compound tilt-rotor cruise (0..24 deg, locked 0 below 30 m AGL),
/// amphibious ocean flotation / takeoff, landing and kneeling on its legs, OEI 8-pod bus tracking, and ventral UCAV bay state.
/// </summary>
internal sealed class Hc90Flight : MonoBehaviour
{
    private void OnEnable() => Hc90Template.LiveCount++;
    private void OnDisable() => Hc90Template.LiveCount = Mathf.Max(0, Hc90Template.LiveCount - 1);

    private const float MaxBank = 18f;
    private const float MaxClimb = 14f;
    private const float RollRate = 5.5f;
    private const float RollAccel = 4.5f;
    private const float ClimbRamp = 2.6f;
    private const float SpeedGain = 0.24f;
    private const float Accel = 2.2f;
    private const float Decel = 1.6f;
    private const float VertGain = 0.85f;
    private const float VertAccel = 2.8f;
    private const float SideGain = 0.85f;
    private const float LateralAccel = 4.5f;
    private const float AttitudeKp = 1.25f;
    private const float AttitudeKd = 2.4f;
    private const float RudderRate = 7.5f;
    private const float TiltRateDegPerSec = 6.5f;
    private const float HoverStrafeMaxMs = 10f;
    private const float HoverStrafeFadeMs = 20f;
    private const float FuelStarveSpoolRate = 0.25f;
    private const float FuelRecoverSpoolRate = 0.5f;
    private const KeyCode BayToggleKey = KeyCode.U;
    private const KeyCode RampsToggleKey = KeyCode.J;

    private static readonly ControlInputs EmptyInputs = new ControlInputs();

    private Aircraft aircraft;
    private Rigidbody rb;
    private Hc90Legs legs;
    private AeroPart[] podOwners = Array.Empty<AeroPart>();
    private AeroPart[] outriggerOwners = Array.Empty<AeroPart>();
    private readonly float[] podHealthBuf = new float[8];
    private float rawBusFraction = 1f;
    private float fuelPowerScale = 1f;
    private bool holding;
    private float heading;
    private float altitude;
    private float bank;
    private float rollRate;
    private float climbCmd;
    private float crashTime;
    private float floorAlt;
    private bool lifting, unevenTold, wasOnGround;

    internal bool HoverLocked { get; private set; }
    internal float TiltDeg { get; private set; }
    internal float RotorRpmRatio { get; private set; } = 1f;
    internal float BusFraction { get; private set; } = 1f;
    internal float BusMw => BusFraction * Hc90Domain.MaxBusMw;
    internal float FuelBurnKgPerSec { get; private set; }
    internal bool FuelStarved { get; private set; }
    internal float BayOpen { get; private set; }
    internal float BayTarget { get; private set; }
    internal float TrapezeExtended { get; private set; }
    internal float TrapezeTarget { get; private set; }
    internal float RampsOpen { get; private set; }
    internal float RampsTarget { get; private set; }
    internal bool Afloat { get; private set; }
    internal float ForwardSpeed { get; private set; }
    internal int PodCount => podOwners.Length;

    internal float PodHealth(int index)
    {
        if (index < 0 || index >= podOwners.Length) return 1f;
        AeroPart p = podOwners[index];
        if (p == null || p.IsDetached() || (aircraft != null && !p.transform.IsChildOf(aircraft.transform))) return 0f;
        if (index < outriggerOwners.Length)
        {
            AeroPart outrigger = outriggerOwners[index];
            if (outrigger != null && (outrigger.IsDetached() || (aircraft != null && !outrigger.transform.IsChildOf(aircraft.transform))))
                return 0f;
        }
        return Mathf.Clamp01(p.hitPoints * 0.01f);
    }

    // True when a missile leaving along `way` would go through one of the ship's own turning rotors.
    internal bool RotorAhead(Vector3 from, Vector3 way)
    {
        Quaternion toPod = Quaternion.Inverse(aircraft.transform.rotation * Quaternion.Euler(TiltDeg, 0f, 0f));
        way = toPod * way;
        for (int i = 0; i < podOwners.Length; i++)
        {
            if (PodHealth(i) <= 0f) continue;
            Vector3 at = toPod * (from - podOwners[i].transform.position);
            if (Hc90Domain.CrossesRotor(at.x, at.y, at.z, way.x, way.y, way.z)) return true;
        }
        return false;
    }

    private void RefreshBusFraction()
    {
        for (int i = 0; i < podHealthBuf.Length; i++) podHealthBuf[i] = PodHealth(i);
        rawBusFraction = Hc90Domain.ComputeBusPowerFraction(podHealthBuf);
        BusFraction = rawBusFraction * fuelPowerScale;
    }

    internal void ToggleHoverLock()
    {
        HoverLocked = !HoverLocked;
        Report(HoverLocked ? "HOVER LOCK" : "TILT CRUISE");
    }

    private static void Report(string text)
    {
        if (SceneSingleton<AircraftActionsReport>.i != null) SceneSingleton<AircraftActionsReport>.i.ReportText("HC-90: " + text, 2f);
    }

    internal bool OnLegs => legs != null && legs.OnGround;
    internal bool Kneeling => legs != null && legs.Kneeling;
    internal bool LegsDown => legs != null && legs.Down;

    internal void SetBayOpen(bool open) => BayTarget = open ? 1f : 0f;
    internal void SetTrapeze(bool deployed) => TrapezeTarget = deployed ? 1f : 0f;
    internal void SetRamps(bool open) => RampsTarget = open ? 1f : 0f;
    internal void ForceTiltInstant(float tiltDeg) => TiltDeg = Mathf.Clamp(tiltDeg, 0f, Hc90Domain.CruiseTiltMaxDeg);
    internal void SetHoverLock(bool locked) => HoverLocked = locked;
    internal void ResetHold() { holding = false; climbCmd = 0f; }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (rb == null) rb = GetComponent<Rigidbody>();
        legs = GetComponent<Hc90Legs>();
        if (aircraft != null && aircraft.GetIRSource() == null)
            aircraft.AddIRSource(new IRSource(transform, 4.5f, false));
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t != null && !nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        var list = new List<AeroPart>(Hc90Domain.PodNodeNames.Length);
        var outriggers = new List<AeroPart>(Hc90Domain.PodNodeNames.Length);
        for (int i = 0; i < Hc90Domain.PodNodeNames.Length; i++)
        {
            if (nodes.TryGetValue(Hc90Domain.PodNodeNames[i], out Transform t) && t != null)
            {
                AeroPart pod = t.GetComponentInParent<AeroPart>(true);
                list.Add(pod);
                Transform parent = pod != null ? pod.transform.parent : null;
                outriggers.Add(parent != null ? parent.GetComponentInParent<AeroPart>(true) : null);
            }
            else
            {
                list.Add(null);
                outriggers.Add(null);
            }
        }
        podOwners = list.ToArray();
        outriggerOwners = outriggers.ToArray();
    }

    private void Update()
    {
        if (aircraft == null) return;
        if (!aircraft.disabled && GameManager.IsLocalAircraft(aircraft) && GameManager.flightControlsEnabled &&
            !InputFieldChecker.InsideInputField && !MapTool.QuickMapActive)
        {
            if (Input.GetKeyDown(BayToggleKey))
            {
                bool open = BayTarget < 0.5f;
                if (open && OnLegs && RampsTarget > 0.5f) Report("RAISE THE RAMPS FIRST");
                else
                {
                    BayTarget = open ? 1f : 0f;
                    TrapezeTarget = open ? 1f : 0f;
                    Report(open ? "BAY & TRAPEZE OPEN" : "BAY & TRAPEZE STOWED");
                }
            }
            if (Input.GetKeyDown(RampsToggleKey))
            {
                bool open = RampsTarget < 0.5f;
                RampsTarget = open ? 1f : 0f;
                if (open && OnLegs) BayTarget = 0f; // the bay doors hang lower than a kneeling keel
                Report(OnLegs ? (open ? "KNEELING, BOW RAMPS DOWN" : "RISING, RAMPS UP") : open ? "RAMPS DEPLOYED" : "RAMPS STOWED");
            }
            if (OnLegs != wasOnGround) Report(OnLegs ? "ON ITS LEGS" : "LEGS CLEAR");
            wasOnGround = OnLegs;
            bool uneven = LegsDown && !legs.CanStand && aircraft.radarAlt < 15f;
            if (uneven && !unevenTold) Report("GROUND TOO UNEVEN FOR THE LEGS");
            unevenTold = uneven;
        }
        // The trapezes reach further down than the legs stand
        if (LegsDown && aircraft.radarAlt < 12f) TrapezeTarget = 0f;
        // The pilot's keys act on the pilot's machine; the others see the ship kneel
        if (!aircraft.LocalSim) RampsTarget = Kneeling ? 1f : 0f;

        float dt = Time.deltaTime;
        BayOpen = Mathf.MoveTowards(BayOpen, BayTarget, dt * 0.35f);
        TrapezeExtended = Mathf.MoveTowards(TrapezeExtended, TrapezeTarget, dt * 0.30f);
        RampsOpen = Mathf.MoveTowards(RampsOpen, RampsTarget, dt * 0.25f);

        RefreshBusFraction();

        float agl = Mathf.Max(0f, aircraft.radarAlt);
        float speed = rb != null ? new Vector2(rb.linearVelocity.x, rb.linearVelocity.z).magnitude : aircraft.speed;
        ForwardSpeed = speed;

        ControlInputs inputs = aircraft.GetInputs() ?? EmptyInputs;
        bool alive = !aircraft.disabled && BusFraction > 0.05f;
        float rpmTarget = alive ? Mathf.Clamp01(0.45f + 0.55f * Mathf.Clamp01(speed / 60f)) : 0f;
        if (alive && (Afloat ? inputs.throttle < 0.08f : OnLegs && !lifting && inputs.throttle < 0.3f)) rpmTarget = 0.22f;
        RotorRpmRatio = Mathf.MoveTowards(RotorRpmRatio, rpmTarget, dt * 0.5f);

        float targetTilt = alive ? Hc90Domain.ComputeTargetTiltDeg(speed, agl, HoverLocked) : 0f;
        TiltDeg = Mathf.MoveTowards(TiltDeg, targetTilt, TiltRateDegPerSec * dt);
    }

    private void FixedUpdate()
    {
        if (aircraft == null || rb == null || !aircraft.LocalSim || rb.isKinematic) { holding = false; return; }
        float dt = Time.fixedDeltaTime;
        Vector3 v = rb.linearVelocity;
        float flatSpeed = new Vector2(v.x, v.z).magnitude;

        // Global Y puts sea level at 0 regardless of vertical floating-origin shifts.
        float globalY = aircraft.GlobalPosition().y;
        legs.Tick();
        // Not the game's radar altitude: that is measured from the feet of a standing ship and never goes below zero
        Hc90Domain.ComputeSurfaceEnvelope(globalY, globalY - (legs.OverWater ? 0f : Mathf.Max(legs.High, 0.51f)), flatSpeed,
            out _, out _, out float submergence, out bool afloat, out float minAlt);
        Afloat = afloat;

        if (aircraft.disabled)
        {
            FuelBurnKgPerSec = 0f;
            Crash(dt, submergence, v);
            return;
        }

        ControlInputs input = aircraft.GetInputs() ?? EmptyInputs;
        float throttle = Mathf.Clamp01(input.throttle);

        RefreshBusFraction();
        List<FuelTank> tanks = aircraft.GetFuelTanks();
        int tankCount = tanks != null ? tanks.Count : 0;
        float totalFuelKg = 0f;
        for (int i = 0; i < tankCount; i++)
        {
            FuelTank t = tanks[i];
            if (t != null && t.fuelMass > 0f) totalFuelKg += t.fuelMass;
        }
        bool hasFuel = tankCount == 0 || totalFuelKg > 0.01f;
        if (hasFuel)
        {
            FuelStarved = false;
            fuelPowerScale = Mathf.MoveTowards(fuelPowerScale, 1f, dt * FuelRecoverSpoolRate);
            BusFraction = rawBusFraction * fuelPowerScale;
            float burn = Hc90Domain.ComputeFuelBurnKgPerSec(BusFraction * Hc90Domain.MaxBusMw, throttle, flatSpeed, Afloat || (legs.OnGround && !lifting));
            FuelBurnKgPerSec = burn;
            if (tankCount > 0 && burn > 0f)
            {
                float drawn = burn * dt;
                aircraft.UseFuel(drawn);
                if (totalFuelKg - drawn <= 0.01f) FuelStarved = true;
            }
        }
        else
        {
            FuelStarved = true;
            FuelBurnKgPerSec = 0f;
            fuelPowerScale = Mathf.MoveTowards(fuelPowerScale, 0f, dt * FuelStarveSpoolRate);
            BusFraction = rawBusFraction * fuelPowerScale;
        }

        if (BusFraction <= 0.05f)
        {
            FuelBurnKgPerSec = 0f;
            Crash(dt, submergence, v);
            return;
        }
        crashTime = 0f;

        if (!holding)
        {
            heading = transform.eulerAngles.y;
            altitude = globalY;
            bank = Mathf.DeltaAngle(0f, -transform.eulerAngles.z);
            holding = true;
        }

        // Standing: all eight feet stay put until the pilot pulls up or opens the throttle, and then until they are well clear
        bool onGround = legs.OnGround;
        bool wantsUp = throttle > 0.3f || input.pitch < -0.3f;
        lifting = wantsUp && (onGround || (lifting && globalY < floorAlt + 2.5f));
        bool held = (onGround && !lifting) || lifting;
        if (lifting) RampsTarget = 0f;
        bool kneel = onGround && !lifting && RampsTarget > 0.5f && BayOpen < 0.01f;
        float floor = legs.Down && legs.CanStand && flatSpeed < 6f ? Hc90Domain.StandAltitude(legs.Low, legs.High, kneel) : minAlt;
        floorAlt = onGround ? Mathf.MoveTowards(floorAlt, floor, Hc90Domain.JackRateMs * dt) : floor;

        float maxSpeed = (HoverLocked ? 22f : Hc90Domain.MaxSpeedMs) * Mathf.Lerp(0.35f, 1f, BusFraction);
        float targetSpeed = Mathf.Lerp(Hc90Domain.MinSpeedMs, maxSpeed, throttle);
        if (held || (Afloat && throttle < 0.08f)) targetSpeed = 0f;

        // Asymmetric yaw authority + smooth coordinated bank
        float leftHealth = (PodHealth(0) + PodHealth(1) + PodHealth(2) + PodHealth(3)) * 0.25f;
        float rightHealth = (PodHealth(4) + PodHealth(5) + PodHealth(6) + PodHealth(7)) * 0.25f;
        float asym = leftHealth - rightHealth;

        float rollInput = Mathf.Clamp(input.roll, -1f, 1f);
        float targetBank = rollInput * MaxBank * Mathf.Clamp01(flatSpeed / 25f);
        rollRate = Mathf.MoveTowards(rollRate, Mathf.Clamp((targetBank - bank) * 1.4f, -RollRate, RollRate), RollAccel * dt);
        bank += rollRate * dt;

        float yawRate = input.yaw * RudderRate + asym * 2.0f;
        if (flatSpeed > 15f)
            yawRate += 9.81f * Mathf.Tan(bank * Mathf.Deg2Rad) / Mathf.Max(flatSpeed, 15f) * Mathf.Rad2Deg;
        if (held) yawRate = 0f;
        heading = Mathf.Repeat(heading + Mathf.Clamp(yawRate, -14f, 14f) * dt, 360f);

        float climbTarget = Mathf.Abs(input.pitch) > 0.05f ? -input.pitch * MaxClimb * BusFraction : 0f;
        if (Afloat && throttle < 0.08f && input.pitch >= -0.05f) climbTarget = 0f;
        if (held) climbTarget = lifting && RampsOpen < 0.05f ? Mathf.Max(climbTarget, 2.5f) : 0f;
        climbCmd = Mathf.MoveTowards(climbCmd, climbTarget, ClimbRamp * dt);
        altitude += climbCmd * dt;
        if (altitude < floorAlt || (onGround && !lifting))
        {
            altitude = floorAlt;
            climbCmd = Mathf.Max(climbCmd, 0f);
        }

        float climb = Mathf.Clamp(climbCmd + (altitude - globalY) * (onGround ? 0.8f : 0.18f), -MaxClimb, MaxClimb);
        if (!Afloat) climb = Mathf.Max(climb, Hc90Domain.FlareRate(globalY - floorAlt));
        Vector3 flatFwd = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
        Vector3 flatRight = new Vector3(flatFwd.z, 0f, -flatFwd.x);
        float fwdSpeed = Mathf.Max(0f, Vector3.Dot(v, flatFwd));
        float strafeBlend = 1f - Mathf.Clamp01(fwdSpeed / HoverStrafeFadeMs);
        float strafeSpeed = rollInput * HoverStrafeMaxMs * strafeBlend * BusFraction;
        if (held || (Afloat && throttle < 0.08f)) strafeSpeed = 0f;

        Vector3 targetVel = flatFwd * targetSpeed + flatRight * strafeSpeed + Vector3.up * climb;
        Vector3 err = targetVel - v;

        float along = Mathf.Clamp(Vector3.Dot(err, flatFwd) * SpeedGain, -Decel, Accel * Mathf.Max(BusFraction, 0.25f));
        float up = Mathf.Clamp(err.y * VertGain, -VertAccel, VertAccel);
        Vector3 sideErr = err - flatFwd * Vector3.Dot(err, flatFwd) - Vector3.up * err.y;
        Vector3 accel = flatFwd * along + Vector3.up * up + Vector3.ClampMagnitude(sideErr * SideGain, LateralAccel);

        // Add smooth pontoon buoyancy force near sea surface
        float buoy = Hc90Domain.ComputeBuoyancyAccel(submergence, v.y);
        if (buoy > 0f && targetVel.y <= 0.5f)
            accel.y = Mathf.Max(accel.y, buoy + Physics.gravity.y);

        rb.AddForce(accel - Physics.gravity, ForceMode.Acceleration);

        // Level for the last metres above the legs' standing height: all eight feet come down together
        float level = legs.Down ? Mathf.Clamp01((globalY - floorAlt - 2f) / 8f) : 1f;
        // Gentle level pitch trim matching tilt-rotor cruise (0 deg hover, slight -2.5 deg nose down forward)
        float pitchTrim = Mathf.Lerp(0f, -2.5f, Mathf.Clamp01(flatSpeed / 60f)) + (held ? 0f : input.pitch * 3.5f * level);
        Steer(pitchTrim, heading, bank, AttitudeKp, AttitudeKd);
    }

    private void Crash(float dt, float submergence, Vector3 v)
    {
        crashTime += dt;
        float buoy = Hc90Domain.ComputeBuoyancyAccel(submergence, v.y);
        if (buoy > 0f)
        {
            rb.AddForce(Vector3.up * buoy, ForceMode.Acceleration);
            Steer(0f, heading, bank * 0.5f, AttitudeKp * 0.7f, AttitudeKd);
            return;
        }
        float support = Mathf.Clamp01(1f - crashTime / 10f) * 0.55f;
        rb.AddForce(-Physics.gravity * support, ForceMode.Acceleration);
        Steer(Mathf.Lerp(0f, 18f, Mathf.Clamp01(crashTime / 12f)), heading, Mathf.Clamp(crashTime * 1.5f, 0f, 28f), 0.7f, 1.4f);
    }

    private void Steer(float pitch, float yaw, float roll, float kp, float kd)
    {
        Quaternion error = Quaternion.Euler(pitch, yaw, -roll) * Quaternion.Inverse(rb.rotation);
        error.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f) angle -= 360f;
        Vector3 torque = float.IsNaN(axis.x) ? Vector3.zero : axis * (angle * Mathf.Deg2Rad * kp);
        rb.AddTorque(torque - rb.angularVelocity * kd, ForceMode.Acceleration);
    }
}
