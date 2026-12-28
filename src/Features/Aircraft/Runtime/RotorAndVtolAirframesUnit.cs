using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Patches;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class RotorAndVtolAirframesUnit : ExtensionUnit
{
    public override string UnitId => "rotor-and-vtol";

    public override Type[] PatchTypes =>
    [
        // SV-78 Shearwater & RH-68 Sparrowhawk
        typeof(Sv78GhostHudPatch),
        typeof(Sv78DoorAutoOpenPatch),
        typeof(Rh68InternalBayLaunchPatch),
        typeof(Rh68InternalBayFirePatch),

        // KR-37 Rosomakha & KRD-9 Kanyuk
        typeof(Kr37ShelterSpawnPatch),
        typeof(Kr37PadSpawnPatch),
        typeof(Kr37SwivelDuctFixedUpdatePatch),
        typeof(Kr37DorsalLaunchPatch),
        typeof(Kr37MissileFixedUpdatePatch),

        // QV-7 Lancehead
        typeof(Qv7ApronSpawnPatch),
        typeof(Qv7BayReleasePatch),

        // CH-56 Condor & FS-76 Black Kite
        typeof(Ch56RotorPhysicsPatch),
        typeof(Ch56HardpointBlockedPatch),
        typeof(Ch56PhysicalRpmGaugePatch),
        typeof(Ch56LegacyRpmGaugePatch),
        typeof(Ch56EngineTelemetryPatch),
        typeof(Ch56SwashRotorCheckCollisionsPatch),
        typeof(Fs76BayLaunchPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        ctx.BindState(
            () => Ch56Settings.Current = new Ch56Settings(ctx.Settings("CH56")),
            () => Ch56Settings.Current = null);

        // VS-4 Skylark
        SkylarkControl skylarkControl = ctx.AddSceneService<SkylarkControl>(80);
        SkylarkNet.Register(ctx, 81);
        Func<Aircraft, bool> platform = a => MissionProfile.AllowsModule("skylark") &&
            a != null && a.definition != null && a.definition.jsonKey == SkylarkTemplate.Key && !a.disabled &&
            a.TryGetComponent(out SkylarkMast mast) && mast.Deployed;
        ctx.BindState(
            () =>
            {
                ScopeBus.RegisterGauge("drive", SkylarkDrive.ReadGauge);
                CommandPlatform.Provider = platform;
            },
            () =>
            {
                ScopeBus.UnregisterGauge("drive", SkylarkDrive.ReadGauge);
                if (CommandPlatform.Provider == platform) CommandPlatform.Provider = null;
            });
        ctx.BindPort(AircraftCapabilityState.SkylarkSlot, new SkylarkCapabilityAdapter(skylarkControl));

        // SV-78 Shearwater
        Sv78Control sv78Control = ctx.AddSceneService<Sv78Control>(82);
        Sv78Net.Register(ctx, 83);
        ctx.BindPort(AircraftCapabilityState.Sv78Slot, new Sv78CapabilityAdapter(sv78Control));

        // RH-68 Sparrowhawk
        Rh68Control rh68Control = ctx.AddSceneService<Rh68Control>(83);
        Rh68Net.Register(ctx, 84);
        ctx.BindState(
            () => ScopeBus.RegisterGauge("rh68-drive", Rh68Propulsion.ReadGauge),
            () => ScopeBus.UnregisterGauge("rh68-drive", Rh68Propulsion.ReadGauge));
        ctx.BindPort(AircraftCapabilityState.Rh68Slot, new Rh68CapabilityAdapter(rh68Control));

        // KR-37 Rosomakha
        Kr37Net.Register(ctx, 82);
        ctx.BindPort(AircraftCapabilityState.Kr37Slot, new Kr37CapabilityAdapter());

        // CH-56 Condor & DLV-2 Sokolnik drone launcher
        Ch56Net.Register(ctx, 86);
        DroneRailNet.Register(ctx, 87);

        // AT-86 Bulwark armoured train
        TrainNet.Register(ctx);
    }

    private sealed class SkylarkCapabilityAdapter : ISkylarkCapabilityPort
    {
        private readonly SkylarkControl controller;

        public SkylarkCapabilityAdapter(SkylarkControl controller) => this.controller = controller;

        public bool Active => MissionProfile.AllowsModule("skylark") && controller != null && controller.Active;
        public int Drive => controller != null ? controller.Drive : 0;
        public int Vector => controller != null ? controller.Vector : 0;
        public string Battery => controller != null ? controller.Battery : string.Empty;
        public bool MastDeployed => controller != null && controller.MastDeployed;

        public bool AutopilotOwnsFans
        {
            get => controller != null && controller.AutopilotOwnsFans;
            set { if (controller != null) controller.AutopilotOwnsFans = value; }
        }

        public void SetDrive(int mode) { if (controller != null) controller.SetDrive(mode); }
        public void SetVector(int mode) { if (controller != null) controller.SetVector(mode); }
        public void ToggleMast() { if (controller != null) controller.ToggleMast(); }
    }

    private sealed class Sv78CapabilityAdapter : ISv78CapabilityPort
    {
        private readonly Sv78Control controller;

        public Sv78CapabilityAdapter(Sv78Control controller) => this.controller = controller;

        public bool Active => MissionProfile.AllowsModule(Sv78Template.Subsystem) && controller != null && controller.Active;
        public int Mode => controller != null ? controller.RequestMode : 0;
        public string Phase => controller != null ? controller.PhaseText : string.Empty;
        public bool DoorsOpen => controller != null && controller.DoorsOpen;
        public string DoorsBlock => controller != null ? controller.DoorsBlock : null;
        public bool HoistDeployed => controller != null && controller.HoistDeployed;
        public string HoistBlock => controller != null ? controller.HoistBlock : null;
        public int EmconMode => controller != null ? controller.EmconMode : 0;
        public string EmconStatus => controller != null ? controller.EmconStatus : string.Empty;
        public bool QuietRotor => controller != null && controller.QuietRotor;
        public bool TfrNoe => controller != null && controller.TfrNoe;

        public void SetMode(int value) { if (controller != null) controller.SetMode((byte)value); }
        public void ToggleDoors() { if (controller != null) controller.ToggleDoors(); }
        public void ToggleHoist() { if (controller != null) controller.ToggleHoist(); }
        public void SetEmcon(int value) { if (controller != null) controller.SetEmcon((byte)value); }
        public void ToggleQuietRotor() { if (controller != null) controller.ToggleQuietRotor(); }
        public void ToggleTfrNoe() { if (controller != null) controller.ToggleTfrNoe(); }
    }

    private sealed class Rh68CapabilityAdapter : IRh68CapabilityPort
    {
        private readonly Rh68Control controller;

        public Rh68CapabilityAdapter(Rh68Control controller) => this.controller = controller;

        public bool Active => MissionProfile.AllowsModule(Rh68Template.Subsystem) && controller != null && controller.Active;
        public int FlightMode => controller != null ? controller.FlightMode : 0;
        public string Phase => controller != null ? controller.PhaseText : string.Empty;
        public int DriveMode => controller != null ? controller.DriveMode : 0;
        public string DriveStatus => controller != null ? controller.DriveStatusText : string.Empty;
        public int EmconMode => controller != null ? controller.EmconMode : 0;
        public string EmconStatus => controller != null ? controller.EmconStatus : string.Empty;
        public bool AlphaBaysOpen => controller != null && controller.AlphaBaysOpen;
        public bool TfrNoe => controller != null && controller.TfrNoe;
        public bool CcaLink => controller != null && controller.CcaLink;
        public bool DeckFolded => controller != null && controller.DeckFolded;
        public string DeckFoldBlock => controller != null ? controller.DeckFoldBlock : null;
        public bool HatchOpen => controller != null && controller.HatchOpen;
        public string HatchBlock => controller != null ? controller.HatchBlock : null;

        public void SetFlightMode(int value) { if (controller != null) controller.SetFlightMode((byte)value); }
        public void SetDriveMode(int value) { if (controller != null) controller.SetDriveMode((byte)value); }
        public void SetEmcon(int value) { if (controller != null) controller.SetEmcon((byte)value); }
        public void ToggleAlphaBays() { if (controller != null) controller.ToggleAlphaBays(); }
        public void ToggleTfrNoe() { if (controller != null) controller.ToggleTfrNoe(); }
        public void ToggleCcaLink() { if (controller != null) controller.ToggleCcaLink(); }
        public void ToggleDeckFold() { if (controller != null) controller.ToggleDeckFold(); }
        public void ToggleHatch() { if (controller != null) controller.ToggleHatch(); }
    }

    private sealed class Kr37CapabilityAdapter : IKr37CapabilityPort
    {
        private static Kr37Propulsion LocalKr37()
        {
            if (!MissionProfile.AllowsModule(Kr37Template.Subsystem)) return null;
            if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft ac, allowEjected: true) || !Kr37Template.Is(ac)) return null;
            return ac.GetComponent<Kr37Propulsion>();
        }

        public bool Active => LocalKr37() != null;
        public bool WingFolded { get { Kr37Propulsion p = LocalKr37(); return p != null && p.WingFolded; } }
        public string WingFoldBlocked { get { Kr37Propulsion p = LocalKr37(); return p != null ? p.WingFoldBlockedReason : null; } }
        public bool VerticalSelected { get { Kr37Propulsion p = LocalKr37(); return p != null && p.VerticalSelected; } }
        public bool VectoringBlocked { get { Kr37Propulsion p = LocalKr37(); return p != null && p.VectoringBlocked; } }

        public void ToggleWingFold() { Kr37Propulsion p = LocalKr37(); if (p != null) p.ToggleWingFold(); }
        public void ToggleVectoring() { Kr37Propulsion p = LocalKr37(); if (p != null) p.ToggleVectoring(); }
    }
}
