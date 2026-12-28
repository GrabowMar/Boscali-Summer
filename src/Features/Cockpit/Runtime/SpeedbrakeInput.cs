using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Presentation;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Decides whether the local player's speedbrake is out, from its key, a HOTAS button, both gamepad triggers or the
/// autopilot; with the setting on, idle throttle does not open it.
/// </summary>
internal static class SpeedbrakeInput
{
    // shortcut: only local ControlInputs.throttle is overridden, so remote clients see stock airbrake/split visuals for the local aircraft; propagate the deployed state through session sync if remote visual parity becomes required.

    internal struct ThrottleOverrideState
    {
        public ControlInputs Inputs;
        public float Throttle;
        public bool Active;
    }

    private readonly struct TriggerBinding
    {
        public readonly int ElementId;
        public readonly SpeedbrakeTrigger Side;
        public readonly bool Negative;

        public TriggerBinding(int elementId, SpeedbrakeTrigger side, bool negative)
        {
            ElementId = elementId;
            Side = side;
            Negative = negative;
        }
    }

    private struct StickTriggers
    {
        public int StickId;
        public TriggerBinding[] Triggers;
    }

    private static ConfigEntry<bool> separateSpeedbrake;
    private static ConfigEntry<bool> qolEnabled;
    private static ConfigEntry<KeyCode> speedbrakeKey;
    private static ConfigEntry<string> hotasConfig;

    private static string hotasText;
    private static bool hotasParsed;
    private static HotasButtonBinding hotasButton;

    private static StickTriggers[] cachedSticks;
    private static int cachedFrame = int.MinValue;
    private static bool cachedHeld;

    private static Aircraft reverseProbeAircraft;
    private static bool reverseProbeHasBrake;
    private static int reverseProbeFrame = int.MinValue;
    private static bool reverseProbeActive;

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
        cachedSticks = null;
        cachedFrame = int.MinValue;
        cachedHeld = false;
        reverseProbeAircraft = null;
        reverseProbeHasBrake = false;
        reverseProbeFrame = int.MinValue;
        reverseProbeActive = false;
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
        if (ModuleServices.TryGet(out AutopilotLandController landing) && landing != null && landing.IsEngagedOn(aircraft))
        {
            ControlInputs inputs = aircraft.GetInputs();
            return inputs != null && inputs.throttle == 0f;
        }
        return ModuleServices.TryGet(out PlayerAutopilot ap) && ap != null && ap.isActiveAndEnabled && ap.RequestsAirbrake(aircraft);
    }

    internal static void NoteAirbrakeReverse(Aircraft aircraft, bool deployWithReverseThrust, float customAxis1)
    {
        if (!deployWithReverseThrust || aircraft == null || !Managed(aircraft)) return;
        int frame = Time.frameCount;
        if (reverseProbeAircraft != aircraft || reverseProbeFrame != frame)
        {
            reverseProbeAircraft = aircraft;
            reverseProbeFrame = frame;
            reverseProbeActive = false;
        }
        reverseProbeHasBrake = true;
        if (customAxis1 < 0.5f) reverseProbeActive = true;
    }

    internal static bool ShouldDeploy(Aircraft aircraft)
    {
        if (!Managed(aircraft)) return false;
        bool input = InputHeld();
        bool landed = aircraft.IsLanded();
        bool autopilot = !input && !landed && AutopilotRequests(aircraft);
        return SpeedbrakeRules.Deployed(true, input, autopilot, false, landed);
    }

    internal static bool TryManagedDeployed(Aircraft aircraft, out bool deployed)
    {
        if (!Managed(aircraft))
        {
            deployed = false;
            return false;
        }
        deployed = ShouldDeploy(aircraft);
        if (!deployed && reverseProbeHasBrake && reverseProbeAircraft == aircraft && reverseProbeFrame != int.MinValue && (uint)(Time.frameCount - reverseProbeFrame) <= 1u)
            deployed = reverseProbeActive;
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
        if (GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField || MapTool.Typing() ||
            !GameManager.flightControlsEnabled || AceRadialMenuUi.IsOpenNow || AvInput.KeyboardGuard.Active ||
            (SceneSingleton<RadialMenuMain>.i != null && RadialMenuMain.IsInUse()))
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
        if (sticks == null || sticks.Count == 0) return false;
        EnsureTriggerCache(sticks);
        for (int i = 0; i < sticks.Count; i++)
        {
            Rewired.Joystick stick = sticks[i];
            TriggerBinding[] triggers = cachedSticks[i].Triggers;
            if (stick == null || triggers.Length == 0) continue;
            bool left = false, right = false;
            for (int k = 0; k < triggers.Length; k++)
            {
                TriggerBinding t = triggers[k];
                if (!ElementPressed(stick.GetElementById(t.ElementId), t.Negative)) continue;
                if (t.Side == SpeedbrakeTrigger.Left) left = true;
                else if (t.Side == SpeedbrakeTrigger.Right) right = true;
                if (left && right) return true;
            }
        }
        return false;
    }

    private static void EnsureTriggerCache(IList<Rewired.Joystick> sticks)
    {
        int count = sticks.Count;
        if (cachedSticks != null && cachedSticks.Length == count)
        {
            bool match = true;
            for (int i = 0; i < count; i++)
            {
                int id = sticks[i] != null ? sticks[i].id : int.MinValue;
                if (cachedSticks[i].StickId != id) { match = false; break; }
            }
            if (match) return;
        }

        var next = new StickTriggers[count];
        var found = new List<TriggerBinding>(4);
        for (int i = 0; i < count; i++)
        {
            Rewired.Joystick stick = sticks[i];
            next[i].StickId = stick != null ? stick.id : int.MinValue;
            found.Clear();
            var identifiers = stick != null ? stick.ElementIdentifiers : null;
            if (identifiers != null)
            {
                for (int k = 0; k < identifiers.Count; k++)
                {
                    Rewired.ControllerElementIdentifier identifier = identifiers[k];
                    if (identifier == null) continue;
                    SpeedbrakeRules.ClassifyTriggerElement(
                        identifier.name, identifier.positiveName, identifier.negativeName,
                        out SpeedbrakeTrigger pos, out SpeedbrakeTrigger neg);
                    if (pos != SpeedbrakeTrigger.None) found.Add(new TriggerBinding(identifier.id, pos, false));
                    if (neg != SpeedbrakeTrigger.None) found.Add(new TriggerBinding(identifier.id, neg, true));
                }
            }
            next[i].Triggers = found.Count > 0 ? found.ToArray() : Array.Empty<TriggerBinding>();
        }
        cachedSticks = next;
    }

    private static bool ElementPressed(Rewired.Controller.Element element, bool negative)
    {
        if (element is Rewired.Controller.Button button) return !negative && button.value;
        if (element is Rewired.Controller.Axis axis) return negative ? axis.value < -0.5f : axis.value > 0.5f;
        return false;
    }

    internal static ThrottleOverrideState BeginOverride(Aircraft aircraft, ControlInputs inputs)
    {
        if (leaked.Active) RestoreLeaked();
        if (inputs == null || !Managed(aircraft))
            return default;

        bool deployed = ShouldDeploy(aircraft);
        if (!SpeedbrakeRules.ThrottleOverride(true, deployed, inputs.throttle, out float replacement))
            return default;

        var state = new ThrottleOverrideState
        {
            Inputs = inputs,
            Throttle = inputs.throttle,
            Active = true,
        };
        inputs.throttle = replacement;
        leaked = state;
        return state;
    }

    internal static void EndOverride(ThrottleOverrideState state)
    {
        if (!state.Active) return;
        if (leaked.Active && ReferenceEquals(leaked.Inputs, state.Inputs)) leaked = default;
        if (state.Inputs != null) state.Inputs.throttle = state.Throttle;
    }

    private static void RestoreLeaked()
    {
        if (!leaked.Active) return;
        ThrottleOverrideState pending = leaked;
        leaked = default;
        if (pending.Inputs != null) pending.Inputs.throttle = pending.Throttle;
    }
}
