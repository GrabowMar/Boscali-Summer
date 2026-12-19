using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static class SpeedbrakeInput
{
    // shortcut: only local ControlInputs.throttle is overridden, so remote clients see stock airbrake/split visuals for the local aircraft; propagate the deployed state through session sync if remote visual parity becomes required.

    internal sealed class ThrottleOverrideState
    {
        public ControlInputs Inputs;
        public float Throttle;
        public bool Active;
    }

    private static ConfigEntry<bool> separateSpeedbrake;
    private static ConfigEntry<bool> qolEnabled;
    private static ConfigEntry<KeyCode> speedbrakeKey;
    private static ConfigEntry<string> hotasConfig;

    private static string hotasText;
    private static bool hotasParsed;
    private static HotasButtonBinding hotasButton;

    private static int cachedFrame = int.MinValue;
    private static bool cachedHeld;

    private static ThrottleOverrideState leaked;

    internal static void Configure(QoLSettings settings)
    {
        Reset();
        if (settings == null) return;
        separateSpeedbrake = settings.SeparateSpeedbrake;
        qolEnabled = settings.Enabled;
        speedbrakeKey = settings.SpeedbrakeKey;
        hotasConfig = settings.SpeedbrakeHotas;
    }

    internal static void Reset()
    {
        RestoreLeaked();
        separateSpeedbrake = null;
        qolEnabled = null;
        speedbrakeKey = null;
        hotasConfig = null;
        hotasText = null;
        hotasParsed = false;
        hotasButton = default;
        cachedFrame = int.MinValue;
        cachedHeld = false;
    }

    internal static bool Managed(Aircraft aircraft)
    {
        if (separateSpeedbrake == null || !separateSpeedbrake.Value) return false;
        if (qolEnabled == null || !qolEnabled.Value) return false;
        if (!MissionProfile.AllowsModule("qol")) return false;
        bool local = aircraft != null && !aircraft.disabled &&
            aircraft.cockpit != null && !aircraft.cockpit.IsDetached() &&
            GameManager.IsLocalAircraft(aircraft);
        return SpeedbrakeRules.Managed(true, true, true, local);
    }

    private static bool AutopilotRequests(Aircraft aircraft)
    {
        if (aircraft == null) return false;
        if (ModuleServices.TryGet(out AutopilotLandController landing) && landing != null && landing.isActiveAndEnabled && landing.IsEngagedOn(aircraft))
        {
            ControlInputs inputs = aircraft.GetInputs();
            return inputs != null && inputs.throttle == 0f;
        }
        return ModuleServices.TryGet(out PlayerAutopilot ap) && ap != null && ap.isActiveAndEnabled && ap.RequestsAirbrake(aircraft);
    }

    // Reverse-thrust airbrake deployment (Airbrake.deployWithReverseThrust) remains a stock independent path and is not reflected by ShouldDeploy or the approach indicator.
    internal static bool ShouldDeploy(Aircraft aircraft) =>
        Managed(aircraft) && !aircraft.IsLanded() && (AutopilotRequests(aircraft) || InputHeld());

    internal static bool TryManagedDeployed(Aircraft aircraft, out bool deployed)
    {
        if (!Managed(aircraft))
        {
            deployed = false;
            return false;
        }
        deployed = ShouldDeploy(aircraft);
        return true;
    }

    internal static bool InputHeld()
    {
        int frame = Time.frameCount;
        if (frame != cachedFrame)
        {
            cachedFrame = frame;
            cachedHeld = Poll();
        }
        return cachedHeld;
    }

    private static bool Poll()
    {
        if (GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField || MapTool.Typing() || !GameManager.flightControlsEnabled)
            return false;

        KeyCode key = speedbrakeKey != null ? speedbrakeKey.Value : KeyCode.None;
        if (key != KeyCode.None && Input.GetKey(key)) return true;
        if (HotasHeld()) return true;
        return BothTriggersHeld();
    }

    private static bool HotasHeld()
    {
        if (hotasConfig == null) return false;
        string text = hotasConfig.Value ?? string.Empty;
        if (!string.Equals(text, hotasText, StringComparison.Ordinal))
        {
            hotasText = text;
            hotasParsed = HotasButtonBinding.TryParse(text, out hotasButton);
            if (!hotasParsed && !string.IsNullOrWhiteSpace(text))
                ModLog.WarnOnce("Speedbrake.Hotas", "SpeedbrakeHotas = \"" + text + "\" is not <device>:<button>; ignored");
        }
        if (!hotasParsed || !Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return false;
        var sticks = Rewired.ReInput.controllers.Joysticks;
        if (sticks == null) return false;
        for (int i = 0; i < sticks.Count; i++)
        {
            Rewired.Joystick stick = sticks[i];
            if (stick != null && hotasButton.Button <= stick.buttonCount &&
                hotasButton.Matches(stick.name) && stick.GetButton(hotasButton.Button - 1)) return true;
        }
        return false;
    }

    private static bool BothTriggersHeld()
    {
        if (!Rewired.ReInput.isReady || Rewired.ReInput.controllers == null) return false;
        var sticks = Rewired.ReInput.controllers.Joysticks;
        if (sticks == null) return false;
        for (int i = 0; i < sticks.Count; i++)
        {
            Rewired.Joystick stick = sticks[i];
            if (stick == null) continue;
            var identifiers = stick.ElementIdentifiers;
            if (identifiers == null) continue;
            bool left = false, right = false;
            for (int k = 0; k < identifiers.Count; k++)
            {
                Rewired.ControllerElementIdentifier identifier = identifiers[k];
                SpeedbrakeTrigger trigger = TriggerFor(identifier);
                if (trigger == SpeedbrakeTrigger.None) continue;
                Rewired.Controller.Element element = stick.GetElementById(identifier.id);
                if (!ElementPressed(element)) continue;
                if (trigger == SpeedbrakeTrigger.Left) left = true;
                else if (trigger == SpeedbrakeTrigger.Right) right = true;
                if (left && right) return true;
            }
        }
        return false;
    }

    private static SpeedbrakeTrigger TriggerFor(Rewired.ControllerElementIdentifier identifier)
    {
        SpeedbrakeTrigger trigger = SpeedbrakeRules.TriggerOf(identifier.name);
        if (trigger != SpeedbrakeTrigger.None) return trigger;
        trigger = SpeedbrakeRules.TriggerOf(identifier.positiveName);
        if (trigger != SpeedbrakeTrigger.None) return trigger;
        return SpeedbrakeRules.TriggerOf(identifier.negativeName);
    }

    private static bool ElementPressed(Rewired.Controller.Element element)
    {
        if (element is Rewired.Controller.Button button) return button.value;
        if (element is Rewired.Controller.Axis axis) return axis.value > 0.5f;
        return false;
    }

    internal static ThrottleOverrideState BeginOverride(Aircraft aircraft, ControlInputs inputs)
    {
        RestoreLeaked();
        var state = new ThrottleOverrideState();
        bool managed = Managed(aircraft);
        if (inputs == null || !managed) return state;

        bool deployed = ShouldDeploy(aircraft);
        if (!SpeedbrakeRules.ThrottleOverride(managed, deployed, inputs.throttle, out float replacement)) return state;

        state.Inputs = inputs;
        state.Throttle = inputs.throttle;
        state.Active = true;
        inputs.throttle = replacement;
        leaked = state;
        return state;
    }

    internal static void EndOverride(ThrottleOverrideState state)
    {
        if (state == null) return;
        if (ReferenceEquals(leaked, state)) leaked = null;
        if (!state.Active) return;
        state.Active = false;
        if (state.Inputs != null) state.Inputs.throttle = state.Throttle;
    }

    private static void RestoreLeaked()
    {
        ThrottleOverrideState pending = leaked;
        leaked = null;
        EndOverride(pending);
    }
}
