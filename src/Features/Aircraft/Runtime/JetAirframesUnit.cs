using System;
using System.Globalization;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Installs the HX-42 Lingfeng, CB-43 Petrel and FS-83 Starling jets: settings, HX-42 coilgun and fly-by-wire patches, their network
/// messages, and the port to the CB-43's systems.
/// </summary>
internal sealed class JetAirframesUnit : ExtensionUnit
{
    public override string UnitId => "jet-airframes";

    public override Type[] PatchTypes =>
    [
        // HX-42 Lingfeng
        typeof(Hx42FlyByWirePatch),
        typeof(Hx42CoilgunBulletAddPatch),
        typeof(Hx42CoilgunTrajectoryPatch),
        // FS-9B Lawin & UC-48 Bustard
        typeof(Fs9LiveryPatch),
        typeof(Fs9EngineTelemetryPatch),
        typeof(Uc48LiveryPatch),
        typeof(Uc48FixedGearPatch),
        typeof(Uc48AiLoadoutPatch),
        typeof(Uc48AiRolloutPatch),
        typeof(Uc48AiDescentPatch),
        typeof(Uc48AiPickPatch),
        typeof(Uc48EngineTelemetryPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        ctx.BindState(
            () => Hx42Settings.Current = new Hx42Settings(ctx.Settings("HX42")),
            () => Hx42Settings.Current = null);

        // HX-42 Lingfeng
        Hx42Net.Register(ctx, 84);
        if (!Application.isBatchMode) ctx.AddSceneService<Hx42CoffinHudOverlay>(85);

        // CB-43 Petrel
        Cb43Net.Register(ctx, 85);
        ctx.BindPort(AircraftCapabilityState.Cb43Slot, new Cb43CapabilityAdapter());

        // FS-83 Starling
        ctx.BindState(
            () => Fs83Settings.Current = new Fs83Settings(ctx.Settings("FS83")),
            () => Fs83Settings.Current = null);
        Fs83Net.Register(ctx, 86);
    }

    private sealed class Cb43CapabilityAdapter : ICb43CapabilityPort
    {
        private static Cb43Systems LocalCb43()
        {
            if (!MissionProfile.AllowsModule(Cb43Template.Subsystem)) return null;
            if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft ac, allowEjected: true) || !Cb43Template.Is(ac)) return null;
            return ac.GetComponent<Cb43Systems>();
        }

        public bool Active => LocalCb43() != null;
        public int EngineMode { get { Cb43Systems s = LocalCb43(); return s != null ? (int)s.EngineMode : 0; } }
        public string Regime { get { Cb43Systems s = LocalCb43(); return s != null ? s.PropulsionRegime : string.Empty; } }
        public string RcsText { get { Cb43Systems s = LocalCb43(); return s != null ? s.LiveRcs.ToString("0.00", CultureInfo.InvariantCulture) + " M2" : string.Empty; } }
        public bool PreOpenBays { get { Cb43Systems s = LocalCb43(); return s != null && s.PreOpenBays; } }
        public bool RampHeld { get { Cb43Systems s = LocalCb43(); return s != null && s.RampHeld; } }
        public bool DircmOn { get { Cb43Systems s = LocalCb43(); return s != null && s.DircmEnabled; } }
        public string DircmStatus { get { Cb43Systems s = LocalCb43(); return s != null ? s.DircmStatusLabel : string.Empty; } }

        public void SetEngineMode(int mode) { Cb43Systems s = LocalCb43(); if (s != null) s.SetEngineMode((Cb43EngineMode)mode); }
        public void TogglePreOpenBays() { Cb43Systems s = LocalCb43(); if (s != null) s.TogglePreOpenBays(); }
        public void ToggleRampHold() { Cb43Systems s = LocalCb43(); if (s != null) s.ToggleRampHold(); }
        public void ToggleDircm() { Cb43Systems s = LocalCb43(); if (s != null) s.ToggleDircm(); }
    }
}
