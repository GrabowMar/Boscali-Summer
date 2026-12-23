using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Runtime scene service for the AOA Limiter & FCS Paddle Override tuning module.
// Tracks the local player aircraft, handles momentary hold + radial-menu toggle latch,
// drives FlyByWire override/recovery via AoaFlyByWirePatch, and applies realistic post-stall
// aerodynamic drag bleed, low-frequency cockpit buffet, TVC boost, and native VaporEffect surge.
internal sealed class AoaLimiterController : MonoBehaviour, ISceneService
{
    internal struct FbwPatchState
    {
        public bool Active;
        public float RestoreAlphaLimiter;
        public float RestoreAlphaStrength;
        public float RestoreMaxPitchVel;
    }

    private sealed class TvcJetEntry
    {
        public Turbojet Jet;
        public Vector3 StockGain;
        public float StockMaxAirspeed;
        public bool Dirty;
    }

    private sealed class TvcFanEntry
    {
        public Turbofan Fan;
        public Vector3 StockGain;
        public float StockMaxAirspeed;
        public bool Dirty;
    }

    private sealed class VaporEntry
    {
        public VaporEmitter Emitter;
        public float StockEmitFrequency;
        public bool Dirty;
    }

    internal static AoaLimiterController Live { get; private set; }

    private ConfigEntry<KeyCode> overrideKey;
    private string keyLabel = "LALT";

    private Aircraft tracked;
    private ControlsFilter.FlyByWire trackedFbw;
    private bool fitted;
    private bool overrideHeld;
    private bool overrideLatched;
    private bool wasOverrideActive;
    private bool lastAudioEngaged;
    private float recoveryTimer;
    private int lastTuningRevision = -1;
    private bool glocChecked;
    private AoaTelemetry telemetry;

    private readonly List<TvcJetEntry> tvcJets = new List<TvcJetEntry>(4);
    private readonly List<TvcFanEntry> tvcFans = new List<TvcFanEntry>(4);
    private readonly List<VaporEntry> vaporEmitters = new List<VaporEntry>(8);
    private readonly List<Turbojet> jetScratch = new List<Turbojet>(4);
    private readonly List<Turbofan> fanScratch = new List<Turbofan>(4);
    private readonly List<TurbineEngine> turbineScratch = new List<TurbineEngine>(4);
    private readonly List<VaporEffect> vaporScratch = new List<VaporEffect>(8);

    public bool Fitted => fitted && tracked != null && !tracked.disabled;
    public bool OverrideEngaged => Fitted && telemetry.OverrideEngaged;
    public bool OverrideLatched => Fitted && overrideLatched;
    public string KeyLabel => keyLabel;

    public bool TryReadTelemetry(out AoaTelemetry snapshot)
    {
        if (!Fitted)
        {
            snapshot = default;
            return false;
        }
        snapshot = telemetry;
        return true;
    }

    public void Configure(ConfigEntry<KeyCode> keyEntry)
    {
        if (overrideKey != null) overrideKey.SettingChanged -= OnKeyChanged;
        overrideKey = keyEntry;
        if (overrideKey != null) overrideKey.SettingChanged += OnKeyChanged;
        RefreshKeyLabel();
    }

    public void ToggleOverride()
    {
        if (!Fitted || !IsAirborne(tracked)) return;
        SetOverride(!overrideLatched);
    }

    public void SetOverride(bool engaged)
    {
        if (!Fitted || !IsAirborne(tracked))
        {
            overrideLatched = false;
            return;
        }
        overrideLatched = engaged;
        if (!engaged) overrideHeld = false;
        SyncOverrideFlagsAndAudio();
    }

    internal void OnAircraftSpawned(Aircraft aircraft)
    {
        if (aircraft == null || !aircraft.LocalSim) return;
        BindAircraft(aircraft);
    }

    private void Awake()
    {
        Live = this;
    }

    private void OnDestroy()
    {
        if (overrideKey != null) overrideKey.SettingChanged -= OnKeyChanged;
        overrideKey = null;
        ReleaseTracked();
        if (Live == this) Live = null;
    }

    public void ResetForScene()
    {
        ReleaseTracked();
    }

    private void Update()
    {
        Aircraft local = null;
        if (!GameManager.GetLocalAircraft(out local) || local == null || local.disabled || !local.LocalSim)
            local = null;

        if (local != tracked)
            BindAircraft(local);

        if (tracked == null)
        {
            telemetry = default;
            return;
        }

        if (lastTuningRevision != AircraftTuning.Revision)
            RefreshFittedState();

        if (!glocChecked)
            TryApplyPendingGloc(tracked);

        if (!fitted)
        {
            overrideHeld = false;
            overrideLatched = false;
            wasOverrideActive = false;
            recoveryTimer = 0f;
            lastAudioEngaged = false;
            RestoreDynamicEffects();
            telemetry = default;
            return;
        }

        bool airborne = IsAirborne(tracked);
        if (!airborne)
        {
            overrideLatched = false;
            overrideHeld = false;
        }
        else
        {
            PollPaddleKey();
        }

        SyncOverrideFlagsAndAudio();
    }

    internal void OnFlyByWirePrefix(
        ControlsFilter.FlyByWire fbw,
        Aircraft aircraft,
        ControlInputs inputs,
        Vector3 localAngularVelocity,
        ref bool stabilityAssist,
        out FbwPatchState state)
    {
        state = default;
        if (!fitted || aircraft == null || aircraft != tracked || fbw == null || fbw != trackedFbw || !fbw.Enabled)
            return;
        if (Hx42Template.Is(aircraft))
            return;
        if (aircraft.disabled || !aircraft.LocalSim || aircraft.rb == null || inputs == null)
            return;

        AircraftTuning.TryGetFbwStock(fbw, out float stockAlpha, out float _, out float stockMaxPitch);
        Vector3 bodyVel = Quaternion.Inverse(aircraft.transform.rotation) * aircraft.rb.linearVelocity;
        float alphaDeg = AoaLimiterDomain.SignedAlphaDeg(bodyVel.y, bodyVel.z);
        float betaDeg = AoaLimiterDomain.SignedBetaDeg(bodyVel.x, bodyVel.y, bodyVel.z);
        bool airborne = IsAirborne(aircraft);
        bool autoHover = aircraft.IsAutoHoverEnabled();
        bool overrideReq = airborne && !autoHover && (overrideHeld || overrideLatched);

        var input = new AoaFlightInput
        {
            AlphaDeg = alphaDeg,
            BetaDeg = betaDeg,
            SpeedMps = aircraft.speed,
            AirDensityKgM3 = aircraft.airDensity,
            CornerSpeedMps = fbw.cornerSpeed,
            StockAlphaLimiterDeg = stockAlpha,
            PitchInput = inputs.pitch,
            PitchAngularVelRadS = localAngularVelocity.x,
            Airborne = airborne,
            OverrideRequested = overrideReq,
            RecoveryTimer = recoveryTimer,
            Dt = Time.fixedDeltaTime,
        };

        AoaControlSolution sol = AoaLimiterDomain.Evaluate(in input, wasOverrideActive);
        wasOverrideActive = sol.OverrideActive;
        recoveryTimer = sol.NextRecoveryTimer;
        telemetry = AoaLimiterDomain.BuildTelemetry(true, true, overrideLatched, in input, in sol);

        // Save nominal carefree values for Postfix restoration so runtime inspection sees clean tuned baselines.
        state.Active = true;
        state.RestoreAlphaLimiter = sol.LimiterDeg;
        state.RestoreAlphaStrength = AoaLimiterDomain.CarefreeLimiterStrength;
        state.RestoreMaxPitchVel = stockMaxPitch * AoaLimiterDomain.CarefreePitchAuthority;

        inputs.pitch = sol.ShapedPitchInput;
        fbw.alphaLimiter = sol.EffectiveAlphaLimiterDeg;
        fbw.alphaLimiterStrength = sol.EffectiveAlphaLimiterStrength;
        fbw.maxPitchAngularVel = stockMaxPitch * sol.PitchAuthorityMultiplier;

        if (sol.OverrideActive)
        {
            stabilityAssist = false;
            fbw.limitFactorSmoothed = Mathf.MoveTowards(fbw.limitFactorSmoothed, sol.OverrideLimitFloor, 6f * Time.fixedDeltaTime);
        }
        else if (sol.Recovering)
        {
            fbw.limitFactorSmoothed = Mathf.MoveTowards(fbw.limitFactorSmoothed, 1f, 3.5f * Time.fixedDeltaTime);
        }

        ApplyAerodynamicEffects(aircraft, in sol);
    }

    private void ApplyAerodynamicEffects(Aircraft aircraft, in AoaControlSolution sol)
    {
        // 1. Realistic post-stall induced/separation drag deceleration opposing velocity vector.
        if (sol.InducedDragDecelMps2 > 0.01f && aircraft.rb != null)
        {
            Vector3 vel = aircraft.rb.linearVelocity;
            float sqr = vel.sqrMagnitude;
            if (sqr > 1f)
            {
                Vector3 drag = -vel / Mathf.Sqrt(sqr) * sol.InducedDragDecelMps2;
                aircraft.rb.AddForce(drag, ForceMode.Acceleration);
                // A flown jet gives each part its own body: the same deceleration on each slows the whole aircraft.
                foreach (UnitPart part in aircraft.GetAllParts())
                    if (part != null && part.rb != null && part.rb != aircraft.rb && !part.IsDetached())
                        part.rb.AddForce(drag, ForceMode.Acceleration);
            }
        }

        // 2. Thrust vectoring gain boost in high-alpha envelope (only when vectoringTransforms exist).
        bool boostTvc = sol.TvcGainMultiplier > 1.001f;
        for (int i = 0; i < tvcJets.Count; i++)
        {
            TvcJetEntry entry = tvcJets[i];
            if (entry.Jet == null) continue;
            if (boostTvc)
            {
                entry.Jet.thrustVectoringGain = entry.StockGain * sol.TvcGainMultiplier;
                entry.Jet.thrustVectoringMaxAirspeed = entry.StockMaxAirspeed * AoaLimiterDomain.TvcMaxAirspeedMultiplier;
                entry.Dirty = true;
            }
            else if (entry.Dirty)
            {
                entry.Jet.thrustVectoringGain = entry.StockGain;
                entry.Jet.thrustVectoringMaxAirspeed = entry.StockMaxAirspeed;
                entry.Dirty = false;
            }
        }
        for (int i = 0; i < tvcFans.Count; i++)
        {
            TvcFanEntry entry = tvcFans[i];
            if (entry.Fan == null) continue;
            if (boostTvc)
            {
                entry.Fan.thrustVectoringGain = entry.StockGain * sol.TvcGainMultiplier;
                entry.Fan.thrustVectoringMaxAirspeed = entry.StockMaxAirspeed * AoaLimiterDomain.TvcMaxAirspeedMultiplier;
                entry.Dirty = true;
            }
            else if (entry.Dirty)
            {
                entry.Fan.thrustVectoringGain = entry.StockGain;
                entry.Fan.thrustVectoringMaxAirspeed = entry.StockMaxAirspeed;
                entry.Dirty = false;
            }
        }

        // 3. Native VaporEffect high-alpha LEX/wing condensation surge (non-contrail, non-transonic emitters only).
        bool surgeVapor = sol.VaporSurge01 > 0.005f;
        for (int i = 0; i < vaporEmitters.Count; i++)
        {
            VaporEntry entry = vaporEmitters[i];
            if (entry.Emitter == null) continue;
            if (surgeVapor)
            {
                entry.Emitter.emitFrequency = entry.StockEmitFrequency * sol.VaporFrequencyMultiplier;
                if (sol.OverrideActive && sol.VaporSurge01 > 0.25f && entry.Emitter.currentOpacity < sol.VaporSurge01)
                    entry.Emitter.currentOpacity = Mathf.MoveTowards(entry.Emitter.currentOpacity, sol.VaporSurge01, 2.5f * Time.fixedDeltaTime);
                entry.Dirty = true;
            }
            else if (entry.Dirty)
            {
                entry.Emitter.emitFrequency = entry.StockEmitFrequency;
                entry.Dirty = false;
            }
        }

        // 4. Subtle low-frequency airframe buffet in 1P cockpit (complements vanilla AoAFeedback high-freq shake).
        if (!Application.isBatchMode && !AvMotion.ReducedMotion && sol.Buffet01 > 0.02f)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam != null && cam.currentState == cam.cockpitState && cam.followingUnit == aircraft)
            {
                float lowFreq = Mathf.Lerp(0.04f, 0.16f, sol.Buffet01) * sol.Buffet01;
                cam.ShakeCamera(lowFreq, 0f);
            }
        }
    }

    private void PollPaddleKey()
    {
        KeyCode key = overrideKey != null ? overrideKey.Value : KeyCode.LeftAlt;
        if (key == KeyCode.None || !CanReadPilotInput(tracked))
        {
            overrideHeld = false;
            return;
        }

        bool down = Input.GetKey(key);
        if (overrideLatched && Input.GetKeyDown(key))
            overrideLatched = false;
        overrideHeld = down;
    }

    private void SyncOverrideFlagsAndAudio()
    {
        bool airborne = IsAirborne(tracked);
        bool autoHover = tracked != null && tracked.IsAutoHoverEnabled();
        bool engaged = fitted && airborne && !autoHover && (overrideHeld || overrideLatched);

        if (engaged != lastAudioEngaged)
        {
            lastAudioEngaged = engaged;
            if (!Application.isBatchMode)
                AvUiSound.Play(engaged ? AvUiCue.Engage : AvUiCue.Release);
        }

        if (fitted && tracked != null)
        {
            telemetry.Fitted = true;
            telemetry.Active = true;
            telemetry.Airborne = airborne;
            telemetry.OverrideEngaged = engaged;
            telemetry.OverrideLatched = overrideLatched;
            telemetry.SpeedMps = tracked.speed;
            if (telemetry.LimiterDeg <= 0f)
            {
                AircraftTuning.TryGetFbwStock(trackedFbw, out float stockAlpha, out float _, out float _);
                telemetry.LimiterDeg = AoaLimiterDomain.CarefreeLimiterDeg(stockAlpha);
                telemetry.AlphaCritDeg = AoaLimiterDomain.AlphaCritDeg;
                telemetry.OverrideCeilingDeg = AoaLimiterDomain.OverrideCeilingDeg;
            }
        }
    }

    private void BindAircraft(Aircraft next)
    {
        ReleaseTracked();
        tracked = next;
        if (tracked == null) return;

        ControlsFilter filter = tracked.GetControlsFilter();
        trackedFbw = filter != null ? filter.GetFlyByWire() : null;
        if (trackedFbw != null && !trackedFbw.Enabled) trackedFbw = null;

        CacheDynamicEffects(tracked);
        RefreshFittedState();
        TryApplyPendingGloc(tracked);
    }

    private void RefreshFittedState()
    {
        lastTuningRevision = AircraftTuning.Revision;
        fitted = tracked != null && trackedFbw != null && trackedFbw.Enabled && AircraftTuning.HasAoaLimiter(tracked);
        if (fitted)
        {
            AircraftTuning.TryGetFbwStock(trackedFbw, out float stockAlpha, out float _, out float _);
            telemetry = new AoaTelemetry
            {
                Fitted = true,
                Active = true,
                Airborne = IsAirborne(tracked),
                LimiterDeg = AoaLimiterDomain.CarefreeLimiterDeg(stockAlpha),
                AlphaCritDeg = AoaLimiterDomain.AlphaCritDeg,
                OverrideCeilingDeg = AoaLimiterDomain.OverrideCeilingDeg,
                SpeedMps = tracked.speed,
            };
        }
        else
        {
            telemetry = default;
        }
    }

    private void TryApplyPendingGloc(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.pilots == null) return;
        for (int i = 0; i < aircraft.pilots.Length; i++)
        {
            Pilot pilot = aircraft.pilots[i];
            if (pilot == null) continue;
            if (pilot.TryGetComponent(out GLOC gloc) && gloc != null)
            {
                AircraftTuning.ApplyGlocForAircraft(aircraft, gloc);
                glocChecked = true;
                return;
            }
        }
    }

    private void CacheDynamicEffects(Aircraft aircraft)
    {
        tvcJets.Clear();
        tvcFans.Clear();
        vaporEmitters.Clear();
        if (aircraft == null) return;

        try
        {
            AircraftTuning.CollectEngines(aircraft, jetScratch, fanScratch, turbineScratch);
            for (int i = 0; i < jetScratch.Count; i++)
            {
                Turbojet jet = jetScratch[i];
                if (jet == null || jet.vectoringTransforms == null || jet.vectoringTransforms.Length == 0) continue;
                tvcJets.Add(new TvcJetEntry
                {
                    Jet = jet,
                    StockGain = jet.thrustVectoringGain,
                    StockMaxAirspeed = jet.thrustVectoringMaxAirspeed,
                });
            }

            for (int i = 0; i < fanScratch.Count; i++)
            {
                Turbofan fan = fanScratch[i];
                if (fan == null || fan.vectoringTransforms == null || fan.vectoringTransforms.Length == 0) continue;
                tvcFans.Add(new TvcFanEntry
                {
                    Fan = fan,
                    StockGain = fan.thrustVectoringGain,
                    StockMaxAirspeed = fan.thrustVectoringMaxAirspeed,
                });
            }

            vaporScratch.Clear();
            aircraft.GetComponentsInChildren(true, vaporScratch);
            AddVaporEmitters(vaporScratch);
            List<UnitPart> parts = aircraft.GetAllParts();
            if (parts != null)
            {
                for (int p = 0; p < parts.Count; p++)
                {
                    UnitPart part = parts[p];
                    if (part == null) continue;
                    vaporScratch.Clear();
                    part.GetComponentsInChildren(true, vaporScratch);
                    AddVaporEmitters(vaporScratch);
                }
            }
        }
        finally
        {
            jetScratch.Clear();
            fanScratch.Clear();
            turbineScratch.Clear();
            vaporScratch.Clear();
        }
    }

    private void AddVaporEmitters(List<VaporEffect> effects)
    {
        for (int e = 0; e < effects.Count; e++)
        {
            VaporEffect vapor = effects[e];
            if (vapor == null || vapor.emitters == null) continue;
            for (int i = 0; i < vapor.emitters.Length; i++)
            {
                VaporEmitter emitter = vapor.emitters[i];
                if (emitter == null || emitter.contrail || emitter.transonic || emitter.emitFrequency <= 0f) continue;
                if (HasVaporEmitter(emitter)) continue;
                vaporEmitters.Add(new VaporEntry
                {
                    Emitter = emitter,
                    StockEmitFrequency = emitter.emitFrequency,
                });
            }
        }
    }

    private bool HasVaporEmitter(VaporEmitter emitter)
    {
        for (int i = 0; i < vaporEmitters.Count; i++)
            if (ReferenceEquals(vaporEmitters[i].Emitter, emitter)) return true;
        return false;
    }

    private void RestoreDynamicEffects()
    {
        for (int i = 0; i < tvcJets.Count; i++)
        {
            TvcJetEntry entry = tvcJets[i];
            if (entry.Dirty && entry.Jet != null)
            {
                entry.Jet.thrustVectoringGain = entry.StockGain;
                entry.Jet.thrustVectoringMaxAirspeed = entry.StockMaxAirspeed;
                entry.Dirty = false;
            }
        }
        for (int i = 0; i < tvcFans.Count; i++)
        {
            TvcFanEntry entry = tvcFans[i];
            if (entry.Dirty && entry.Fan != null)
            {
                entry.Fan.thrustVectoringGain = entry.StockGain;
                entry.Fan.thrustVectoringMaxAirspeed = entry.StockMaxAirspeed;
                entry.Dirty = false;
            }
        }
        for (int i = 0; i < vaporEmitters.Count; i++)
        {
            VaporEntry entry = vaporEmitters[i];
            if (entry.Dirty && entry.Emitter != null)
            {
                entry.Emitter.emitFrequency = entry.StockEmitFrequency;
                entry.Dirty = false;
            }
        }
    }

    private void ReleaseTracked()
    {
        RestoreDynamicEffects();
        tvcJets.Clear();
        tvcFans.Clear();
        vaporEmitters.Clear();
        tracked = null;
        trackedFbw = null;
        fitted = false;
        overrideHeld = false;
        overrideLatched = false;
        wasOverrideActive = false;
        lastAudioEngaged = false;
        recoveryTimer = 0f;
        lastTuningRevision = -1;
        glocChecked = false;
        telemetry = default;
    }

    private static bool IsAirborne(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled) return false;
        return aircraft.airborne || (aircraft.radarAlt > 2.5f && !aircraft.gearDeployed) || aircraft.radarAlt > 6f;
    }

    internal static bool CanReadPilotInput(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || !aircraft.LocalSim) return false;
        if (!GameManager.flightControlsEnabled || GameplayUI.GameIsPaused || Time.timeScale <= 0f) return false;
        if (DynamicMap.mapMaximized || InputFieldChecker.InsideInputField) return false;
        if ((SceneSingleton<RadialMenuMain>.i != null && RadialMenuMain.IsInUse()) || AvInput.KeyboardGuard.Active) return false;
        if (CursorManager.GetFlag(CursorFlags.Chat | CursorFlags.Dialogue | CursorFlags.GameMenu | CursorFlags.SelectionMenu)) return false;
        if (AircraftCapabilityState.Drones.Piloting) return false;

        EventSystem events = EventSystem.current;
        if (events != null)
        {
            GameObject selected = events.currentSelectedGameObject;
            if (selected != null && selected.TryGetComponent(out TMP_InputField field) && field != null && field.isFocused)
                return false;
        }

        if (Rewired.ReInput.isReady && Rewired.ReInput.controllers != null)
        {
            Rewired.Keyboard kb = Rewired.ReInput.controllers.Keyboard;
            if (kb != null && !kb.enabled) return false;
        }

        return true;
    }

    private void OnKeyChanged(object sender, EventArgs e) => RefreshKeyLabel();

    private void RefreshKeyLabel()
    {
        KeyCode key = overrideKey != null ? overrideKey.Value : KeyCode.LeftAlt;
        keyLabel = FormatKey(key);
        AircraftTuning.AoaOverrideKeyLabel = keyLabel;
    }

    private static string FormatKey(KeyCode key) => key switch
    {
        KeyCode.None => "UNBOUND",
        KeyCode.LeftAlt => "LALT",
        KeyCode.RightAlt => "RALT",
        KeyCode.LeftControl => "LCTRL",
        KeyCode.RightControl => "RCTRL",
        KeyCode.LeftShift => "LSHIFT",
        KeyCode.RightShift => "RSHIFT",
        KeyCode.Space => "SPACE",
        _ => key.ToString().ToUpperInvariant(),
    };
}
