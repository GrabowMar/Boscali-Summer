using System;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Ground;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Runs AUTOLAND on the local player's aircraft: checks whether it may engage, flies the landing in place of the pilot's
/// input, and lets go on stick movement.
/// </summary>
internal sealed class AutopilotLandController : ISceneService
{
    internal static AutopilotLandController Active { get; private set; }

    private readonly LandingSession session = new LandingSession();
    private AutopilotSettings settings;
    private bool inputSettled;
    private bool failureReported;

    public bool IsEngaged => session.IsEngaged;

    internal bool TryHudLanding(out LandingSnapshot view) => session.TrySnapshot(out view);

    public void Teardown()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        ResetForScene();
        settings = null;
    }

    public void Configure(AutopilotSettings config)
    {
        settings = config;
        if (config != null) Active = this;
        else if (ReferenceEquals(Active, this)) Active = null;
    }

    public bool IsEngagedOn(Aircraft candidate) => session.IsEngagedOn(candidate);

    public bool CanEngage(Aircraft candidate)
    {
        if (settings != null && !settings.Enabled.Value) return false;
        if (!MissionProfile.AllowsModule("autopilot")) return false;
        if (IsEngaged || !GameAccess.IsLive(candidate) || !GameManager.IsLocalAircraft(candidate)) return false;
        if (candidate.IsLanded()) return false;
        if (candidate.cockpit == null || candidate.cockpit.IsDetached() || candidate.autopilot == null) return false;
        if (candidate.NetworkHQ == null || candidate.definition == null) return false;
        if (!GameManager.flightControlsEnabled || GameplayUI.GameIsPaused) return false;
        return true;
    }

    public void Toggle()
    {
        if (IsEngaged)
        {
            Disengage("Autopilot: cancelled");
            return;
        }
        Engage();
    }

    public bool TakeOver(Pilot pilot)
    {
        if (!IsEngaged) return false;
        if (!MissionProfile.AllowsModule("autopilot") || (settings != null && !settings.Enabled.Value))
        {
            Disengage("Autopilot: off");
            return false;
        }

        Aircraft local = pilot != null ? pilot.aircraft : null;
        Aircraft bound = session.BoundAircraft;
        if (local == null || local != bound || !CanContinue(local))
        {
            Disengage("Autopilot: released");
            return false;
        }
        if (!inputSettled)
        {
            if (!ManualInput()) inputSettled = true;
        }
        else if (ManualInput())
        {
            Disengage("Autopilot: manual input");
            return false;
        }

        try
        {
            LandingOutcome outcome = session.Step(out string message);
            if (outcome != LandingOutcome.Continue) Disengage(message);
        }
        catch (Exception e)
        {
            if (!failureReported)
            {
                failureReported = true;
                Plugin.Logger?.LogError("Autopilot landing failed: " + e);
            }
            Disengage("Autopilot: released");
            return false;
        }
        return IsEngaged;
    }

    private void Engage()
    {
        GameAccess.TryGetLiveLocalAircraft(out Aircraft candidate);
        if (!CanEngage(candidate))
        {
            Report("Autopilot: unavailable");
            return;
        }

        if (!session.Begin(candidate, out string message))
        {
            if (message != null) Report(message);
            ResetForScene();
            return;
        }

        if (ModuleServices.TryGet(out PlayerAutopilot holds) && holds != null && holds.Engaged)
            holds.ClearForLanding();

        inputSettled = !ManualInput();
        failureReported = false;
        if (message != null) Report(message);
        HoldSkylarkFans(true);
    }

    private static void HoldSkylarkFans(bool held)
    {
        if (AircraftCapabilityState.Skylark.Available) AircraftCapabilityState.Skylark.AutopilotOwnsFans = held;
    }

    private void Disengage(string message)
    {
        session.RestoreControlsAndRelease();
        HoldSkylarkFans(false);
        inputSettled = false;
        failureReported = false;
        if (message != null) Report(message);
    }

    private static void Report(string message)
    {
        AircraftActionsReport report = SceneSingleton<AircraftActionsReport>.i;
        if (report != null) report.ReportText(message, 5f);
    }

    private static bool CanContinue(Aircraft local) =>
        !local.disabled && !local.HasEjected() && local.cockpit != null && !local.cockpit.IsDetached() &&
        local.NetworkHQ != null && local.autopilot != null &&
        GameManager.flightControlsEnabled && !GameplayUI.GameIsPaused;

    private static bool ManualInput()
    {
        Rewired.Player player = GameManager.playerInput;
        if (player != null && AutopilotLandPolicy.ManualAxisOverride(
                player.GetAxis("Pitch"), player.GetAxis("Roll"), player.GetAxis("Yaw"),
                AutopilotLandPolicy.ManualAxisThreshold)) return true;
        if (PlayerSettings.virtualJoystickEnabled)
        {
            FlightHud hud = SceneSingleton<FlightHud>.i;
            if (hud != null && hud.virtualJoystickPos != null &&
                AutopilotLandPolicy.VirtualJoystickOverride(
                    hud.virtualJoystickPos.transform.localPosition.magnitude,
                    AutopilotLandPolicy.ManualAxisThreshold)) return true;
        }
        return false;
    }

    public void ResetForScene()
    {
        session.Reset();
        HoldSkylarkFans(false);
        inputSettled = false;
        failureReported = false;
    }
}
