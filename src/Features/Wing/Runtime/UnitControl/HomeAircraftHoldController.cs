using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight;
using BoscaliSummer.Features.Wing.Domain.UnitControl;

namespace BoscaliSummer.Features.Wing.Runtime.UnitControl;

/// <summary>
/// Holds the player's own live <see cref="Aircraft"/> in a gentle orbit (fixed-wing) or steady hover (rotary/tiltwing)
/// while the player directly controls a ground vehicle, ship, or emplacement.
/// Also prevents losing the home aircraft from interrupting possession with a forced map popup or WingTakeover modal.
/// </summary>
internal sealed class HomeAircraftHoldController
{
    private const float OrbitRadiusMeters = 2600f;
    private const float MinSafePlaneRadarAlt = 300f;
    private const float MinSafeHeloRadarAlt = 80f;

    private Aircraft homeAircraft;
    private GlobalPosition orbitCenter;
    private Vector3 holdHeading = Vector3.forward;
    private float holdAltitude;
    private float holdThrottle;
    private float orbitAngleRad;
    private bool isRotary;
    private bool active;
    private bool lostNotified;
    private float suppressAutoMapUntil;

    public static HomeAircraftHoldController ActiveInstance { get; private set; }

    public bool IsActive => active && homeAircraft != null && !homeAircraft.disabled;
    public Aircraft HomeAircraft => homeAircraft != null && !homeAircraft.disabled ? homeAircraft : null;
    public bool ShouldSuppressAutoMap => Time.unscaledTime < suppressAutoMapUntil;

    /// <summary>True while <c>WingService.WatchPlayerLoss</c> should skip offering <c>WingTakeover</c>.</summary>
    public static bool IsHoldingPlayerLoss
    {
        get
        {
            HomeAircraftHoldController inst = ActiveInstance;
            return inst != null && (inst.active || Time.unscaledTime < inst.suppressAutoMapUntil);
        }
    }

    public HomeAircraftStatus Status
    {
        get
        {
            if (!active) return HomeAircraftStatus.None;
            if (homeAircraft == null || homeAircraft.disabled || homeAircraft.HasEjected())
                return HomeAircraftStatus.Destroyed;
            return isRotary ? HomeAircraftStatus.Hovering : HomeAircraftStatus.Orbiting;
        }
    }

    public void Begin(Aircraft aircraft)
    {
        ActiveInstance = this;
        lostNotified = false;
        suppressAutoMapUntil = 0f;

        if (aircraft == null || aircraft.disabled || aircraft.HasEjected())
        {
            homeAircraft = null;
            active = false;
            return;
        }

        homeAircraft = aircraft;
        active = true;

        ControlInputs inputs = aircraft.GetInputs();
        holdThrottle = Mathf.Clamp01(inputs.throttle);
        if (aircraft.countermeasureTrigger && aircraft.countermeasureManager != null)
            aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex);

        isRotary = aircraft.autopilot is AutopilotHelo || aircraft.autopilot is AutopilotTiltwing;
        GlobalPosition pos = aircraft.GlobalPosition();
        float minRadarAlt = isRotary ? MinSafeHeloRadarAlt : MinSafePlaneRadarAlt;
        holdAltitude = pos.y + Mathf.Max(0f, minRadarAlt - aircraft.radarAlt);

        Vector3 flatFwd = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
        holdHeading = flatFwd.sqrMagnitude > 1e-4f ? flatFwd.normalized : Vector3.forward;

        // Place orbit center perpendicular to current heading so entry into orbit is smooth
        Vector3 right = Vector3.Cross(Vector3.up, holdHeading).normalized;
        orbitCenter = pos + right * OrbitRadiusMeters;
        Vector3 radial = (pos - orbitCenter);
        orbitAngleRad = Mathf.Atan2(radial.z, radial.x);
    }

    public void End()
    {
        if (homeAircraft != null && !homeAircraft.disabled)
        {
            ControlInputs inputs = homeAircraft.GetInputs();
            if (homeAircraft.IsLanded())
            {
                inputs.throttle = 0f;
                inputs.brake = 1f;
            }
            else
            {
                inputs.pitch = 0f;
                inputs.roll = 0f;
                inputs.yaw = 0f;
            }
        }

        homeAircraft = null;
        active = false;
        lostNotified = false;
        suppressAutoMapUntil = 0f;
    }

    public void Reset()
    {
        homeAircraft = null;
        active = false;
        lostNotified = false;
        suppressAutoMapUntil = 0f;
        if (ReferenceEquals(ActiveInstance, this)) ActiveInstance = null;
    }

    public bool HoldsPilot(Pilot pilot)
    {
        if (!active || pilot == null || homeAircraft == null || homeAircraft.disabled)
            return false;

        return homeAircraft.pilots != null && homeAircraft.pilots.Length > 0 && homeAircraft.pilots[0] == pilot;
    }

    public void TickWatch(bool currentlyPossessingSurface)
    {
        if (!active) return;
        if (!currentlyPossessingSurface)
        {
            End();
            return;
        }

        bool alive = homeAircraft != null && !homeAircraft.disabled && !homeAircraft.HasEjected();
        if (!alive && !lostNotified)
        {
            lostNotified = true;
            suppressAutoMapUntil = Time.unscaledTime + 15f;
            HudBus.Notice("unit-control", HudTone.Warning, "HOME AIRCRAFT LOST",
                UnitControlState.GameMaster ? "The live editor stays open" : "Remaining in surface unit");
            try
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map != null && DynamicMap.mapMaximized)
                    map.Minimize();
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("UnitControl.HomeLostMinimizeMap", ex);
            }
        }
    }

    public void ApplyHoldFixedUpdate()
    {
        if (!active || homeAircraft == null || homeAircraft.disabled || !homeAircraft.LocalSim)
            return;

        if (homeAircraft.IsLanded())
        {
            DroneFlightController.HoldHomeAircraft(homeAircraft, holdHeading, holdAltitude, 0f);
            return;
        }

        if (isRotary)
        {
            ControlInputs inputs = homeAircraft.GetInputs();
            inputs.brake = 0f;
            if (homeAircraft.autopilot != null)
            {
                GlobalPosition hoverPos = orbitCenter;
                // Keep rotary aircraft near its capture point rather than circling 2.6 km out
                GlobalPosition currentPos = homeAircraft.GlobalPosition();
                hoverPos = new GlobalPosition(currentPos.x, holdAltitude, currentPos.z);
                homeAircraft.autopilot.AutoAim(hoverPos, 0f, holdHeading, Vector3.zero, false);
            }
            else
            {
                DroneFlightController.HoldHomeAircraft(homeAircraft, holdHeading, holdAltitude, holdThrottle);
            }
            homeAircraft.FilterInputs();
            return;
        }

        if (homeAircraft.autopilot is AutopilotPlane plane)
        {
            ControlInputs inputs = homeAircraft.GetInputs();
            AircraftParameters parms = homeAircraft.GetAircraftParameters();
            float cruise = parms != null ? parms.cruiseThrottle : 0.72f;
            inputs.throttle = Mathf.Max(holdThrottle, cruise);
            inputs.brake = 0f;

            float speed = Mathf.Max(homeAircraft.speed, 110f);
            float angularStep = (speed / OrbitRadiusMeters) * Time.fixedDeltaTime;
            orbitAngleRad -= angularStep; // smooth right-hand orbit
            float leadAngle = orbitAngleRad - 0.35f;

            GlobalPosition aim = new GlobalPosition(
                orbitCenter.x + Mathf.Cos(leadAngle) * OrbitRadiusMeters,
                holdAltitude,
                orbitCenter.z + Mathf.Sin(leadAngle) * OrbitRadiusMeters);

            // Safety terrain floor check via current radarAlt
            if (homeAircraft.radarAlt < MinSafePlaneRadarAlt * 0.75f)
                aim.y = Mathf.Max(aim.y, homeAircraft.GlobalPosition().y + (MinSafePlaneRadarAlt - homeAircraft.radarAlt));

            plane.AutoAim(aim, true, false, false, 0.55f, 35f, false, 0f, Vector3.zero);
            homeAircraft.FilterInputs();
            return;
        }

        DroneFlightController.HoldHomeAircraft(homeAircraft, holdHeading, holdAltitude, holdThrottle);
    }
}
