using System;
using System.Collections.Generic;
using BepInEx.Logging;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes;

internal sealed class AircraftModule : FeatureModule
{
    internal static ManualLogSource Log { get; private set; }

    // Vanguard weapons live in the content pack; without it their patches and services would chase missing definitions.
    private static bool HasVanguard => ContentPack.Present;

    public override string Id => "aircraft";
    public override string DisplayName => "Aircraft & Vanguard";

    public override ModuleMetadata[] SubSystems => HasVanguard
        ? new[]
        {
            new ModuleMetadata("megaplane", "KY-44 Groza"),
            new ModuleMetadata("nightjar", "XF-72 Nightjar"),
            new ModuleMetadata("gigafly", "GIGAFLY"),
            new ModuleMetadata("skylark", "VS-4 Skylark"),
            new ModuleMetadata("sv78", "SV-78 Shearwater"),
            new ModuleMetadata("rh68", "RH-68 Sparrowhawk"),
            new ModuleMetadata("kr37", "KR-37 Rosomakha"),
            new ModuleMetadata("hx42", "HX-42 Lingfeng"),
            new ModuleMetadata("cb43", "CB-43 Petrel"),
            new ModuleMetadata(Vx77Domain.Subsystem, "VX-77 Stargazer"),
            new ModuleMetadata(Ch56Domain.Subsystem, "CH-56 Condor"),
            new ModuleMetadata(Fs76Domain.Subsystem, "FS-76 Black Kite"),
            new ModuleMetadata(PalagliderDomain.Subsystem, "Palaglider"),
            new ModuleMetadata(GroundSpecs.Subsystem, "Ground vehicles"),
            new ModuleMetadata("vanguard", "Vanguard weapons"),
            new ModuleMetadata(AircraftTuning.ModuleId, "Aircraft tuning parts"),
        }
        : new[]
        {
            new ModuleMetadata("megaplane", "KY-44 Groza"),
            new ModuleMetadata("nightjar", "XF-72 Nightjar"),
            new ModuleMetadata("gigafly", "GIGAFLY"),
            new ModuleMetadata("skylark", "VS-4 Skylark"),
            new ModuleMetadata("sv78", "SV-78 Shearwater"),
            new ModuleMetadata("rh68", "RH-68 Sparrowhawk"),
            new ModuleMetadata("kr37", "KR-37 Rosomakha"),
            new ModuleMetadata("hx42", "HX-42 Lingfeng"),
            new ModuleMetadata("cb43", "CB-43 Petrel"),
            new ModuleMetadata(Vx77Domain.Subsystem, "VX-77 Stargazer"),
            new ModuleMetadata(Ch56Domain.Subsystem, "CH-56 Condor"),
            new ModuleMetadata(Fs76Domain.Subsystem, "FS-76 Black Kite"),
            new ModuleMetadata(PalagliderDomain.Subsystem, "Palaglider"),
            new ModuleMetadata(GroundSpecs.Subsystem, "Ground vehicles"),
            new ModuleMetadata(AircraftTuning.ModuleId, "Aircraft tuning parts"),
        };

    public override Type[] PatchTypes
    {
        get
        {
            var types = new List<Type>(88)
            {
                // Airframe catalogue & hangars (deterministic order: content pack -> Skylark -> Megaplane -> Nightjar -> Gigafly)
                typeof(AirframesEncyclopediaPatch),
                typeof(GigaflyPrefabRegistrationPatch),
                typeof(AirframesGameVersionPatch),
                typeof(AirframesHangarAvailabilityPatch),
                typeof(AirframesSupplyPatch),
                typeof(LiveryRendererPatch),
                typeof(PowerSupplySetFullyChargedPatch),
                typeof(PowerSupplySpawnChargePatch),
                typeof(LostNozzleDownwashPatch),
                typeof(PartBodyCentrePatch),
                typeof(MergedLiftPointPatch),
                typeof(VtolLandingAimPatch),
                typeof(VtolFinalPatch),
                typeof(NightjarFlarePatch),
                typeof(VtolLandingPowerPatch),

                // XF-72 Nightjar
                typeof(NightjarTaxiSteeringPatch),
                typeof(NightjarHookStrutPatch),
                typeof(NightjarSpeedCheckPatch),
                typeof(NightjarSimplePhysicsPatch),
                typeof(NightjarComplexPhysicsPatch),
                typeof(NightjarAiBoosterPatch),
                typeof(NightjarTankEffectsPatch),
                typeof(NightjarTankFirePatch),
                typeof(NightjarDetachPatch),
                typeof(NightjarMassPatch),

                // KY-44 Groza (Megaplane)
                typeof(MegaplaneAeroInitializePatch),
                typeof(MegaplanePhysicsLodPatch),
                typeof(MegaplaneSimplePhysicsBreakGuardPatch),
                typeof(MegaplaneParentDetachPatch),
                typeof(MegaplaneShockwaveBreakGuardPatch),
                typeof(MegaplaneFragTracePatch),
                typeof(MegaplaneFilterPatch),
                typeof(PalagliderPhysicsPatch),
                typeof(PalagliderFilterPatch),
                typeof(PalagliderSeatPatch),
                typeof(PalagliderStockPatch),
                typeof(PalagliderJumpPatch),
                typeof(PalagliderMapPatch),
                typeof(MegaplaneMassPatch),
                typeof(MegaplaneSelfHitPatch),
                typeof(MegaplaneTurretPatch),
                typeof(MegaplaneCargoSpawnCorridorPatch),
                typeof(MegaplaneLoadoutPatch),
                typeof(MegaplaneAiLoadoutPatch),
                typeof(MegaplaneSavedLoadoutPatch),
                typeof(MegaplaneCargoStationPatch),
                typeof(MegaplanePresetMenuPatch),
                typeof(MegaplanePresetDropdownPatch),
                typeof(MegaplaneBatteryFirePatch),
                typeof(MegaplaneBatterySafetyPatch),
                typeof(MegaplaneBatteryBulletPatch),
                typeof(MegaplaneBatteryVolleyPatch),
                typeof(MegaplaneFreeAimPatch),
                typeof(MegaplaneCrosshairPatch),
                typeof(MegaplaneBatteryAimPatch),
                typeof(MegaplaneGunLayPatch),
                typeof(MegaplaneCargoRollPatch),
                typeof(MegaplaneGunInterlockPatch),
                typeof(MegaplaneTurretSearchPatch),
                typeof(MegaplaneKeepSelectionPatch),
                typeof(MegaplaneTurretPriorityPatch),
                typeof(MegaplaneTurretScopePatch),
                typeof(MegaplaneTurretRpcPatch),
                typeof(MegaplaneTargetCycleLaunchPatch),
                typeof(MegaplaneTargetCycleGunPatch),
                typeof(MegaplaneSiloSelectPatch),
                typeof(MegaplaneSiloFirePatch),
                typeof(MegaplanePreviewPatch),
                typeof(MegaplaneHideSelectionPatch),
                typeof(MegaplaneSelectionDestroyPatch),
                typeof(MegaplaneHangarAirStartPatch),
                typeof(MegaplaneStatusInitializePatch),

                // Native hangar tools & tuning parts (Hx42GlocPatch runs before TuningGlocPatch so CGS scales reclined seat rate)
                typeof(HangarMenuPatch),
                typeof(HiredPaintPatch),
                typeof(HangarPreviewPatch),
                typeof(HangarRefreshPatch),
                typeof(HangarPickPatch),
                typeof(HangarCameraPatch),
                typeof(HangarRecallPatch),
                typeof(TuningSpawnPatch),
                typeof(Hx42GlocPatch),
                typeof(TuningGlocPatch),
                typeof(AoaFlyByWirePatch),

                typeof(NozzleGauge3dPatch),

                // VS-4 Skylark
                typeof(SkylarkAeroInitializePatch),
                typeof(SkylarkSilentRunningPatch),
                typeof(SkylarkBatteryFuelPatch),
                typeof(SkylarkDroneCommandPatch),
                typeof(SkylarkModeButtonPatch),
                typeof(SkylarkGearSelfContactPatch),
                typeof(SkylarkLiveryPatch),
                typeof(SkylarkNozzleGaugePatch),
                typeof(SkylarkNozzleCaptionPatch),
                typeof(SkylarkCoilsDryPatch),

                // SV-78 Shearwater
                typeof(Sv78AeroInitializePatch),
                typeof(Sv78FlightCommandPatch),
                typeof(Sv78ModeButtonPatch),
                typeof(Sv78GhostHudPatch),
                typeof(Sv78GearSelfContactPatch),
                typeof(Sv78LiveryPatch),
                typeof(Sv78NozzleGaugePatch),
                typeof(Sv78NozzleCaptionPatch),
                typeof(Sv78DoorAutoOpenPatch),

                // RH-68 Sparrowhawk
                typeof(Rh68AeroInitializePatch),
                typeof(Rh68SilentRunningPatch),
                typeof(Rh68BatteryFuelPatch),
                typeof(Rh68FlightCommandPatch),
                typeof(Rh68ModeButtonPatch),
                typeof(Rh68GearSelfContactPatch),
                typeof(Rh68LiveryPatch),
                typeof(Rh68NozzleGaugePatch),
                typeof(Rh68NozzleCaptionPatch),
                typeof(Rh68ChinGunSafetyPatch),
                typeof(Rh68InternalBayLaunchPatch),
                typeof(Rh68InternalBayFirePatch),
                typeof(Rh68StatusReportPatch),
                // KR-37 Rosomakha & KRD-9 Kanyuk
                typeof(Kr37ShelterSpawnPatch),
                typeof(Kr37PadSpawnPatch),
                typeof(Kr37AeroInitializePatch),
                typeof(Kr37SetComplexPhysicsPatch),
                typeof(Kr37SpawnWeaponsPatch),
                typeof(Kr37NozzleGaugePatch),
                typeof(Kr37LiveryPatch),
                typeof(Kr37FlightCommandPatch),
                typeof(Kr37SwivelDuctFixedUpdatePatch),
                typeof(Kr37TakeoffButtonPatch),
                typeof(Kr37TurbojetFixedUpdatePatch),
                typeof(Kr37DorsalLaunchPatch),
                typeof(Kr37MissileFixedUpdatePatch),
                typeof(Kr37StatusInitializePatch),
                typeof(PartDamageMarksPatch),
                typeof(Kr37StatusReportPatch),

                // HX-42 Lingfeng
                typeof(Hx42AeroInitializePatch),
                typeof(Hx42SetComplexPhysicsPatch),
                typeof(Hx42SpawnWeaponsPatch),
                typeof(Hx42LiveryPatch),
                typeof(Hx42TurbojetFixedUpdatePatch),
                typeof(Hx42FlyByWirePatch),
                typeof(Hx42StatusInitializePatch),
                typeof(Hx42StatusReportPatch),
                typeof(Hx42CoilgunBulletAddPatch),
                typeof(Hx42CoilgunTrajectoryPatch),

                // CB-43 Petrel
                typeof(Cb43AeroInitializePatch),
                typeof(Cb43SetComplexPhysicsPatch),
                typeof(Cb43SpawnWeaponsPatch),
                typeof(Cb43LiveryPatch),
                typeof(Cb43StatusReportPatch),
                typeof(Cb43AiLoadoutPatch),
                typeof(Vx77RailSafetyPatch),
                typeof(Vx77LiveryPatch),

                // CH-56 Condor
                typeof(Ch56AeroInitializePatch),
                typeof(Ch56SetComplexPhysicsPatch),
                typeof(Ch56SpawnWeaponsPatch),
                typeof(Ch56LiveryPatch),
                typeof(Ch56StatusReportPatch),
                typeof(Ch56RotorPhysicsPatch),
                typeof(Ch56HardpointBlockedPatch),
                typeof(Ch56AiLoadoutPatch),
                typeof(Ch56PresetMenuPatch),
                typeof(Ch56PresetDropdownPatch),
                typeof(Ch56PhysicalRpmGaugePatch),
                typeof(Ch56LegacyRpmGaugePatch),
                typeof(Ch56EngineTelemetryPatch),
                typeof(Ch56SwashRotorCheckCollisionsPatch),
                typeof(Fs76SetComplexPhysicsPatch),
                typeof(Fs76SpawnWeaponsPatch),
                typeof(Fs76BayLaunchPatch),
                typeof(Fs76LiveryPatch),
            };

            if (HasVanguard)
            {
                types.AddRange(new[]
                {
                    // Vanguard weapons, pods & flight
                    typeof(VanguardArticulationPatch),
                    typeof(VanguardInitializePatch),
                    typeof(VanguardSeekPatch),
                    typeof(VanguardSlowChecksPatch),
                    typeof(SkywellLaunchPatch),
                    typeof(SkywellHoldPatch),
                    typeof(SkywellFilterPatch),
                    typeof(SkywellPalletArtPatch),
                    typeof(SkywellPalletDropPatch),
                    typeof(SkywellPalletShownPatch),
                    typeof(SkywellPalletListingPatch),
                    typeof(SkywellPalletOfferPatch),
                    typeof(SkywellPalletStoragePatch),
                    typeof(TorpedoCollisionsPatch),
                    typeof(LanceFirePatch),
                    typeof(LanceAttachPatch),
                    typeof(LanceRemoteShotPatch),
                    typeof(LanceArmorPenetratePatch),
                    typeof(LanceTurbineThrottlePatch),
                    typeof(HawcxGlowPatch),
                    typeof(DroneWreckPatch),

                // Drone pilot & roster
                typeof(DronePilotAxesPatch),
                typeof(DronePilotActionsPatch),
                typeof(DronePilotSteeringPatch),
                typeof(DronePrefabRegistrationPatch),
                typeof(DroneParkedMissilePatch),
                typeof(DroneAirframeEjectPatch),
                typeof(DroneAirframeOrbitMovePatch),
                typeof(DroneAirframeChaseMovePatch),

                // Countermeasure pods & runtime stores
                typeof(AegisRegisterPatch),
                typeof(AegisCountermeasureOrderPatch),
                typeof(AegisCountermeasureRemovalPatch),
                typeof(AegisCountermeasureRearmPatch),
                typeof(AegisIndicatorPatch),
                typeof(Countermeasure3dPatch),
                typeof(AegisCombatHudPatch),
                typeof(AegisFinsPatch),
                typeof(AlexRegisterPatch),
                typeof(HiddenPodRegisterPatch),
                typeof(AiLoadoutFilterPatch),
                typeof(AiLoadoutBlockPatch),
                typeof(StorePrefabsPatch),
                typeof(StoreBlockedPatch),

                // SA-74N fallout & blast
                typeof(Sa74DetonatePatch),
                typeof(Sa74ReleasedPatch),
                typeof(Sa74DetonationReplayPatch),
                typeof(Sa74SavedLoadoutPatch),
                typeof(Sa74BlastTargetsPatch),
                typeof(Sa74WinterPatch),
                typeof(Sa74PressureTimingPatch),
                typeof(Sa74LightningPatch),
                typeof(Sa74NativeBlastAudioPatch),
                typeof(Sa74BuildingRegistrationPatch),
                typeof(Sa74MapBuildingRegistrationPatch),
                });
                types.AddRange(Vanguard2EwWiring.PatchTypes);
                types.AddRange(Vanguard2OrdnanceWiring.PatchTypes);
                types.AddRange(Vanguard2GroundWiring.PatchTypes);
            }

            return types.ToArray();
        }
    }

    public override void Install(ModuleContext ctx)
    {
        Log = ctx.Logger;
        ctx.OnTeardown(() => Log = null);

        // Settings
        MegaplaneSettings.Current = new MegaplaneSettings(ctx.Settings("Megaplane"));

        // The retired preview flag was false even for players who never saw the experiment.
        // Bind a separate preference for the native menu extension so everyone gets it once.
        SettingsSection hangarSettings = ctx.Settings("Hangar");
        HangarConsole.Enabled = hangarSettings.ClientToggle("LoadoutTools", true,
            "Show the new aircraft screen with saved setups, tuning, livery pictures and the airfield map, and reopen it on your last aircraft and setup. Off brings back the game's own menu.",
            "New aircraft screen", "Pick aircraft, weapons, liveries, setups, tuning and airfields in one screen. Off brings back the game's own menu and keeps your setups.",
            SettingsTab.Panels);
        AircraftTuning.Configure(hangarSettings.Entry("TuningSetups", "",
            "Tuning parts fitted per aircraft. Edit these in the hangar's Tuning tab."));
        HangarConsole.SavedPresets = hangarSettings.Entry("PlayerPresets", "",
            "Named aircraft setups saved from the hangar, including loadout, fuel, livery and tuning.");
        HangarConsole.LastAircraft = hangarSettings.Entry("LastAircraft", "",
            "Aircraft picked last in the hangar. The menu opens on it again.");
        HangarConsole.LastSetups = hangarSettings.Entry("LastSetups", "",
            "Last loadout, fuel and livery used on each aircraft, restored after a game restart.");
        HangarAircraftPage.Favourites = hangarSettings.Entry("Favourites", "",
            "Aircraft marked with a star in the hangar.");
        ctx.AddHangarPage(new HangarPageEntry("aircraft", 10, AvIcon.Plane, "Aircraft", "Pick and compare aircraft", () => new HangarAircraftPage()));
        ctx.AddHangarPage(new HangarPageEntry("weapons", 20, AvIcon.Rocket, "Weapons", "Arm one station at a time", () => new HangarWeaponsPage()));
        ctx.AddHangarPage(new HangarPageEntry("livery", 30, AvIcon.Sticker, "Livery", "Pick a livery from pictures", () => new HangarLiveryPage()));
        ctx.AddHangarPage(new HangarPageEntry("tuning", 40, AvIcon.AdjustmentsHorizontal, "Tuning", "Fit tuning parts", () => new HangarTuningPage()));
        ctx.AddHangarPage(new HangarPageEntry("setups", 50, AvIcon.Bookmark, "Setups", "Save and load complete setups", () => new HangarSetupsPage()));
        ctx.AddHangarPage(new HangarPageEntry("airfield", 60, AvIcon.Runway, "Airfield", "Start from another airfield", () => new HangarAirfieldPage()));
        BepInEx.Configuration.ConfigEntry<UnityEngine.KeyCode> aoaOverrideKey = hangarSettings.Key(
            "AoaOverrideKey", UnityEngine.KeyCode.LeftAlt,
            "Hold while airborne with the AOA Limiter & Paddle tuning part fitted to override the carefree AoA limiter for post-stall maneuvering.",
            "AOA PADDLE OVERRIDE",
            "Hold in flight to engage FCS Paddle Override when the AOA Limiter & Paddle tuning part is fitted (also toggleable in the C flight menu).");
        AoaLimiterController aoaController = ctx.AddSceneService<AoaLimiterController>(52);
        aoaController.Configure(aoaOverrideKey);
        AircraftCapabilityState.Aoa.Bind(
            (out AoaTelemetry t) =>
            {
                if (aoaController != null) return aoaController.TryReadTelemetry(out t);
                t = default;
                return false;
            },
            () => aoaController != null && aoaController.Fitted,
            () => aoaController != null && aoaController.OverrideEngaged,
            () => aoaController != null && aoaController.OverrideLatched,
            () => aoaController != null ? aoaController.KeyLabel : AircraftTuning.AoaOverrideKeyLabel,
            () => { if (aoaController != null) aoaController.ToggleOverride(); });
        ctx.OnTeardown(() =>
        {
            AircraftCapabilityState.Aoa.Unbind();
            HangarConsole.CloseAll();
            HangarConsole.Enabled = null;
            HangarConsole.SavedPresets = null;
            HangarConsole.LastAircraft = HangarConsole.LastSetups = HangarAircraftPage.Favourites = null;
            HangarConsole.ForgetSession();
            AircraftTuning.Reset();
        });

        // KY-44 Groza
        AircraftCapabilityState.CarrierBay.Bind(
            MegaplaneBayControls.TryRead,
            MegaplaneBayControls.Request,
            MegaplaneBayControls.OpenDockSlots,
            MegaplaneBayControls.CanDockAircraft,
            MegaplaneBayControls.DockAircraft);
        AircraftCapabilityState.Groza.Bind(
            MegaplaneControls.TryRead,
            MegaplaneControls.CycleFireMode,
            MegaplaneControls.CycleRailMode,
            MegaplaneControls.ToggleRampHold,
            MegaplaneControls.ToggleCargoDropAll);
        AircraftCapabilityState.TargetCycle.Bind(
            () => MegaplaneTargetCycle.Enabled,
            MegaplaneTargetCycle.Toggle);
        ctx.AddSceneService<MegaplaneNet>(55);
        ctx.AddNetMessage<MegaplaneStateMessage>(MegaplaneWire.WriteState, MegaplaneWire.ReadState, onClient: MegaplaneNet.ReceiveState);
        ctx.AddNetMessage<MegaplaneAskMessage>(MegaplaneWire.WriteAsk, MegaplaneWire.ReadAsk, onServer: MegaplaneNet.ReceiveAsk);
        ctx.AddNetMessage<MegaplaneDamageSeed>(MegaplaneDamageSeed.Write, MegaplaneDamageSeed.Read, onClient: MegaplaneNet.ReceiveDamage);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += MegaplaneNet.OnClientAuthenticated;
        ctx.AddNetMessage<TuningKitMessage>(TuningNet.Write, TuningNet.Read, onServer: TuningNet.FromOwner, onClient: TuningNet.FromHost);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += TuningNet.Replay;
        if (!UnityEngine.Application.isBatchMode) ctx.AddSceneService<MegaplaneOperationsHud>(57);

        // XF-72 Nightjar
        Predicate<Aircraft> orbitalCapable = a => a != null && a.definition != null && a.definition.jsonKey == NightjarTemplate.Key;
        Predicate<Aircraft> orbitalBooster = a => orbitalCapable(a) && NightjarBooster.IsFitted(a);
        AircraftCapabilityState.OrbitalCapableProvider = orbitalCapable;
        AircraftCapabilityState.OrbitalBoosterFittedProvider = orbitalBooster;
        AircraftCapabilityState.IsOrbitalSortie = orbitalBooster;
        Func<Aircraft, UnityEngine.KeyCode> ownView = a => a == null || a.definition == null ? UnityEngine.KeyCode.None
            : a.definition.jsonKey == Ch56Domain.JsonKey && Ch56Settings.Current != null ? Ch56Settings.Current.CraneViewKey.Value
            : MegaplaneTemplate.Is(a) && MegaplaneSettings.Current != null && CameraStateManager.cameraMode == CameraMode.cockpit
                ? MegaplaneSettings.Current.BridgeViewKey.Value : UnityEngine.KeyCode.None;
        AircraftCapabilityState.OwnViewKey = ownView;
        ctx.AddNetMessage<NightjarCloakState>(NightjarCloakNet.Write, NightjarCloakNet.Read, onClient: NightjarCloakNet.Receive);

        // GIGAFLY
        if (!UnityEngine.Application.isBatchMode) ctx.AddClientEffect(ctx.AddSceneService<GigaflyAtmosphere>(58));

        // VS-4 Skylark
        SkylarkControl skylarkControl = ctx.AddSceneService<SkylarkControl>(80);
        ctx.AddSceneService<SkylarkNet>(81);
        ctx.AddNetMessage<SkylarkIntent>(SkylarkNet.WriteIntent, SkylarkNet.ReadIntent, onServer: SkylarkNet.ReceiveIntent);
        ctx.AddNetMessage<SkylarkState>(SkylarkNet.WriteState, SkylarkNet.ReadState, onClient: SkylarkNet.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += SkylarkNet.OnClientAuthenticated;
        AircraftCapabilityState.Skylark.Bind(
            () => MissionProfile.AllowsModule("skylark") && skylarkControl.Active,
            () => skylarkControl.Drive,
            () => skylarkControl.Vector,
            () => skylarkControl.Battery,
            skylarkControl.SetDrive,
            skylarkControl.SetVector,
            () => skylarkControl.MastDeployed,
            skylarkControl.ToggleMast,
            () => skylarkControl.AutopilotOwnsFans,
            v => skylarkControl.AutopilotOwnsFans = v);
        ScopeBus.RegisterGauge("drive", SkylarkDrive.ReadGauge);
        Func<Aircraft, bool> platform = a => MissionProfile.AllowsModule("skylark") &&
            a.definition != null && a.definition.jsonKey == SkylarkTemplate.Key && !a.disabled &&
            a.TryGetComponent(out SkylarkMast mast) && mast.Deployed;
        CommandPlatform.Provider = platform;

        // SV-78 Shearwater
        Sv78Control sv78Control = ctx.AddSceneService<Sv78Control>(82);
        ctx.AddSceneService<Sv78Net>(83);
        ctx.AddNetMessage<Sv78Intent>(Sv78Net.WriteIntent, Sv78Net.ReadIntent, onServer: Sv78Net.ReceiveIntent);
        ctx.AddNetMessage<Sv78State>(Sv78Net.WriteState, Sv78Net.ReadState, onClient: Sv78Net.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += Sv78Net.OnClientAuthenticated;
        AircraftCapabilityState.Sv78.Bind(
            () => MissionProfile.AllowsModule(Sv78Template.Subsystem) && sv78Control.Active,
            () => sv78Control.RequestMode,
            () => sv78Control.PhaseText,
            () => sv78Control.DoorsOpen,
            () => sv78Control.DoorsBlock,
            () => sv78Control.HoistDeployed,
            () => sv78Control.HoistBlock,
            () => sv78Control.EmconMode,
            () => sv78Control.EmconStatus,
            () => sv78Control.QuietRotor,
            () => sv78Control.TfrNoe,
            v => sv78Control.SetMode((byte)v),
            sv78Control.ToggleDoors,
            sv78Control.ToggleHoist,
            v => sv78Control.SetEmcon((byte)v),
            sv78Control.ToggleQuietRotor,
            sv78Control.ToggleTfrNoe);

        // RH-68 Sparrowhawk
        Rh68Control rh68Control = ctx.AddSceneService<Rh68Control>(83);
        ctx.AddSceneService<Rh68Net>(84);
        ctx.AddNetMessage<Rh68Intent>(Rh68Net.WriteIntent, Rh68Net.ReadIntent, onServer: Rh68Net.ReceiveIntent);
        ctx.AddNetMessage<Rh68State>(Rh68Net.WriteState, Rh68Net.ReadState, onClient: Rh68Net.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += Rh68Net.OnClientAuthenticated;
        ScopeBus.RegisterGauge("rh68-drive", Rh68Propulsion.ReadGauge);
        AircraftCapabilityState.Rh68.Bind(
            () => MissionProfile.AllowsModule(Rh68Template.Subsystem) && rh68Control.Active,
            () => rh68Control.FlightMode,
            () => rh68Control.PhaseText,
            () => rh68Control.DriveMode,
            () => rh68Control.DriveStatusText,
            () => rh68Control.EmconMode,
            () => rh68Control.EmconStatus,
            () => rh68Control.AlphaBaysOpen,
            () => rh68Control.TfrNoe,
            () => rh68Control.CcaLink,
            () => rh68Control.DeckFolded,
            () => rh68Control.DeckFoldBlock,
            () => rh68Control.HatchOpen,
            () => rh68Control.HatchBlock,
            v => rh68Control.SetFlightMode((byte)v),
            v => rh68Control.SetDriveMode((byte)v),
            v => rh68Control.SetEmcon((byte)v),
            rh68Control.ToggleAlphaBays,
            rh68Control.ToggleTfrNoe,
            rh68Control.ToggleCcaLink,
            rh68Control.ToggleDeckFold,
            rh68Control.ToggleHatch);
        // KR-37 Rosomakha
        Kr37Net.Configure(ctx.Net);
        ctx.AddSceneService<Kr37Net>(82);
        ctx.AddNetMessage<Kr37Intent>(Kr37Net.WriteIntent, Kr37Net.ReadIntent, onServer: Kr37Net.ReceiveIntent);
        ctx.AddNetMessage<Kr37State>(Kr37Net.WriteState, Kr37Net.ReadState, onClient: Kr37Net.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += Kr37Net.OnClientAuthenticated;
        Func<Kr37Propulsion> localKr37 = () =>
        {
            if (!MissionProfile.AllowsModule(Kr37Template.Subsystem)) return null;
            if (!GameManager.GetLocalAircraft(out Aircraft ac) || ac == null || ac.disabled || !Kr37Template.Is(ac)) return null;
            return ac.GetComponent<Kr37Propulsion>();
        };
        AircraftCapabilityState.Kr37.Bind(
            () => localKr37() != null,
            () => { Kr37Propulsion p = localKr37(); return p != null && p.WingFolded; },
            () => { Kr37Propulsion p = localKr37(); return p != null ? p.WingFoldBlockedReason : null; },
            () => { Kr37Propulsion p = localKr37(); if (p != null) p.ToggleWingFold(); },
            () => { Kr37Propulsion p = localKr37(); return p != null && p.VerticalSelected; },
            () => { Kr37Propulsion p = localKr37(); return p != null && p.VectoringBlocked; },
            () => { Kr37Propulsion p = localKr37(); if (p != null) p.ToggleVectoring(); });

        // HX-42 Lingfeng
        Hx42Settings.Current = new Hx42Settings(ctx.Settings("HX42"));
        Hx42Net.Configure(ctx.Net);
        ctx.AddSceneService<Hx42Net>(84);
        ctx.AddNetMessage<Hx42Intent>(Hx42Net.WriteIntent, Hx42Net.ReadIntent, onServer: Hx42Net.ReceiveIntent);
        ctx.AddNetMessage<Hx42State>(Hx42Net.WriteState, Hx42Net.ReadState, onClient: Hx42Net.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += Hx42Net.OnClientAuthenticated;
        if (!UnityEngine.Application.isBatchMode) ctx.AddSceneService<Hx42CoffinHudOverlay>(85);

        // CB-43 Petrel
        Cb43Net.Configure(ctx.Net);
        ctx.AddSceneService<Cb43Net>(85);
        ctx.AddNetMessage<Cb43Intent>(Cb43Net.WriteIntent, Cb43Net.ReadIntent, onServer: Cb43Net.ReceiveIntent);
        ctx.AddNetMessage<Cb43State>(Cb43Net.WriteState, Cb43Net.ReadState, onClient: Cb43Net.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += Cb43Net.OnClientAuthenticated;
        Func<Cb43Systems> localCb43 = () =>
        {
            if (!MissionProfile.AllowsModule(Cb43Template.Subsystem)) return null;
            if (!GameManager.GetLocalAircraft(out Aircraft ac) || ac == null || ac.disabled || !Cb43Template.Is(ac)) return null;
            return ac.GetComponent<Cb43Systems>();
        };
        AircraftCapabilityState.Cb43.Bind(
            () => localCb43() != null,
            () => { Cb43Systems s = localCb43(); return s != null ? (int)s.EngineMode : 0; },
            () => { Cb43Systems s = localCb43(); return s != null ? s.PropulsionRegime : string.Empty; },
            () => { Cb43Systems s = localCb43(); return s != null ? s.LiveRcs.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " M2" : string.Empty; },
            () => { Cb43Systems s = localCb43(); return s != null && s.PreOpenBays; },
            () => { Cb43Systems s = localCb43(); return s != null && s.RampHeld; },
            () => { Cb43Systems s = localCb43(); return s != null && s.DircmEnabled; },
            () => { Cb43Systems s = localCb43(); return s != null ? s.DircmStatusLabel : string.Empty; },
            v => { Cb43Systems s = localCb43(); if (s != null) s.SetEngineMode((Cb43EngineMode)v); },
            () => { Cb43Systems s = localCb43(); if (s != null) s.TogglePreOpenBays(); },
            () => { Cb43Systems s = localCb43(); if (s != null) s.ToggleRampHold(); },
            () => { Cb43Systems s = localCb43(); if (s != null) s.ToggleDircm(); });

        PalagliderJumpNet.Configure(ctx.Net);
        ctx.AddNetMessage<PalagliderStick>(PalagliderJumpNet.Write, PalagliderJumpNet.Read, onServer: PalagliderJumpNet.Receive);

        // CH-56 Condor
        Ch56Settings.Current = new Ch56Settings(ctx.Settings("CH56"));
        Ch56Net.Configure(ctx.Net);
        ctx.AddSceneService<Ch56Net>(86);
        ctx.AddNetMessage<Ch56Intent>(Ch56Net.WriteIntent, Ch56Net.ReadIntent, onServer: Ch56Net.ReceiveIntent);
        ctx.AddNetMessage<Ch56State>(Ch56Net.WriteState, Ch56Net.ReadState, onClient: Ch56Net.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += Ch56Net.OnClientAuthenticated;

        // DLV-2 Sokolnik drone launcher
        ctx.AddSceneService<DroneRailNet>(87);
        ctx.AddNetMessage<DroneRailOrder>(DroneRailNet.WriteOrder, DroneRailNet.ReadOrder, onServer: DroneRailNet.ReceiveOrder);
        ctx.AddNetMessage<DroneLauncherSync>(DroneRailNet.WriteState, DroneRailNet.ReadState, onClient: DroneRailNet.ReceiveState);
        if (ctx.Net != null) ctx.Net.ClientAuthenticated += DroneRailNet.OnClientAuthenticated;

        ctx.OnTeardown(() =>
        {
            if (ctx.Net != null)
            {
                ctx.Net.ClientAuthenticated -= MegaplaneNet.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= TuningNet.Replay;
                ctx.Net.ClientAuthenticated -= SkylarkNet.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= Sv78Net.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= Rh68Net.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= Kr37Net.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= Hx42Net.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= Cb43Net.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= Ch56Net.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= DroneRailNet.OnClientAuthenticated;
            }
            DroneRailState.Unbind();
            AircraftCapabilityState.CarrierBay.Unbind();
            AircraftCapabilityState.Groza.Unbind();
            AircraftCapabilityState.TargetCycle.Unbind();
            MegaplaneTargetCycle.ClearPending();
            MegaplanePreviewPatch.ClearDisplaced();
            MegaplaneSettings.Current = null;
            if (AircraftCapabilityState.OrbitalCapableProvider == orbitalCapable) AircraftCapabilityState.OrbitalCapableProvider = null;
            if (AircraftCapabilityState.OrbitalBoosterFittedProvider == orbitalBooster) AircraftCapabilityState.OrbitalBoosterFittedProvider = null;
            if (AircraftCapabilityState.IsOrbitalSortie == orbitalBooster) AircraftCapabilityState.IsOrbitalSortie = null;
            if (AircraftCapabilityState.OwnViewKey == ownView) AircraftCapabilityState.OwnViewKey = null;
            AircraftCapabilityState.Skylark.Unbind();
            AircraftCapabilityState.Sv78.Unbind();
            AircraftCapabilityState.Rh68.Unbind();
            ScopeBus.UnregisterGauge("drive", SkylarkDrive.ReadGauge);
            ScopeBus.UnregisterGauge("rh68-drive", Rh68Propulsion.ReadGauge);
            if (CommandPlatform.Provider == platform) CommandPlatform.Provider = null;
            // SkylarkTemplate, MegaplaneTemplate (Groza) and ContentPack persist by design: Encyclopedia.AfterLoad registers them once.
            NightjarTemplate.Reset();
            GigaflyTemplate.Reset();
            PalagliderTemplate.Reset();
            PalagliderJumpNet.Reset();
            SkylarkDrive.ResetStatic();
            SkylarkFlightMode.ResetStatic();
            SkylarkAirframeMeshes.ClearOriginalMeshes();
            SkylarkControl.FansHeld = false;
            Sv78Template.Reset();
            Sv78Net.ResetStatic();
            Rh68Template.Reset();
            Rh68Net.ResetStatic();
            AircraftCapabilityState.Kr37.Unbind();
            Kr37Template.Reset();
            Kr37Net.ResetStatic();
            Hx42Settings.Current = null;
            Hx42Template.Reset();
            Hx42Net.ResetStatic();
            AircraftCapabilityState.Cb43.Unbind();
            Cb43Template.Reset();
            Vx77Template.Reset();
            Cb43Net.ResetStatic();
            Ch56Settings.Current = null;
            Ch56Template.Reset();
            Fs76Template.Reset();
            Ch56Net.ResetStatic();
            AircraftThrustFx.ReleaseCachedAssets();
            CockpitScreenTextures.DisposeAll();
            DroneAirframeTemplate.Reset();
            GroundTemplates.Reset();
        });

        if (!HasVanguard) return;

        // Vanguard weapons, pods, drones & SA-74N
        var droneControls = new DroneControlSettings(ctx.Settings("DroneControls"));

        TorchBoost.Register(ctx);
        SunspearPod.Register(ctx);
        StormcellPod.Register(ctx);
        MantaStore.Register();
        ApogeeStore.Register();
        Sa74Store.Register(ctx);
        // Fixed Vanguard 2.0 RuntimeStores order (identical on host and clients): EW -> Ordnance/Utilities -> Ground/Glider.
        Vanguard2EwWiring.RegisterStores(ctx);
        Vanguard2OrdnanceWiring.RegisterStores(ctx);
        Vanguard2GroundWiring.RegisterStores(ctx);

        ctx.AddSceneService<RuntimeStoreService>(55);
        ctx.AddSceneService<VanguardPricing>(60);
        ctx.AddSceneService<VanguardHudFeeds>(60);
        ctx.AddSceneService<AegisService>(60);
        ctx.AddSceneService<LanceService>(60);
        ctx.AddSceneService<MaldxService>(60);
        ctx.AddSceneService<LanceFxPlayer>(60);
        ctx.AddSceneService<LanceEngineDraw>(60);
        SkywellService skywell = ctx.AddSceneService<SkywellService>(60);
        ctx.AddSceneService<SkywellVisuals>(60);
        SkywellHud skywellHud = ctx.AddSceneService<SkywellHud>(60);
        ctx.AddSceneService<RemoraHud>(60);
        ctx.AddSceneService<SkywellScopeFeed>(60);

        VanguardNet net = ctx.AddSceneService<VanguardNet>(60);
        ctx.AddSceneService<SkywellNet>(60);
        ctx.AddSceneService<LanceNet>(60);
        ctx.AddSceneService<RemoraNet>(60);
        ctx.AddSceneService<Sa74Net>(60);
        if (!UnityEngine.Application.isBatchMode) ctx.AddSceneService<Sa74MapLayer>(65);

        ctx.AddNetMessage<VanguardDroneOrder>(VanguardNet.WriteOrder, VanguardNet.ReadOrder, onServer: VanguardNet.ReceiveOrder);
        ctx.AddNetMessage<VanguardDroneState>(VanguardNet.WriteState, VanguardNet.ReadState, onClient: VanguardNet.ReceiveState);
        ctx.AddNetMessage<VanguardDroneControls>(VanguardNet.WriteControls, VanguardNet.ReadControls, onServer: VanguardNet.ReceiveControls);
        ctx.AddNetMessage<SkywellIntent>(SkywellNet.WriteIntent, SkywellNet.ReadIntent, onServer: SkywellNet.ReceiveIntent);
        ctx.AddNetMessage<SkywellState>(SkywellNet.WriteState, SkywellNet.ReadState, onClient: SkywellNet.ReceiveState);
        ctx.AddNetMessage<LanceIntent>(LanceNet.WriteIntent, LanceNet.ReadIntent, onServer: LanceNet.ReceiveIntent);
        ctx.AddNetMessage<LanceFx>(LanceNet.WriteFx, LanceNet.ReadFx, onClient: LanceNet.ReceiveFx);
        ctx.AddNetMessage<RemoraState>(RemoraNet.WriteState, RemoraNet.ReadState, onClient: RemoraNet.Receive);
        ctx.AddNetMessage<Sa74State>(Sa74Net.WriteState, Sa74Net.ReadState, onClient: Sa74Net.Receive);
        ctx.AddNetMessage<AegisEvent>(AegisNet.Write, AegisNet.Read, onClient: AegisNet.Receive);
        ctx.AddNetMessage<AlexEjection>(AlexNet.Write, AlexNet.Read, onClient: AlexNet.Receive);
        ctx.AddNetMessage<GlaiveOpening>(GlaiveOpening.Write, GlaiveOpening.Read, onClient: GlaiveOpening.Receive);
        ctx.AddNetMessage<KestrelState>(KestrelNet.Write, KestrelNet.Read, onClient: KestrelNet.Receive);
        ctx.AddNetMessage<MaldjEvent>(MaldjNet.Write, MaldjNet.Read, onClient: MaldjNet.Receive);
        ctx.AddNetMessage<MaldxEvent>(MaldxNet.Write, MaldxNet.Read, onClient: MaldxNet.Receive);
        ctx.AddNetMessage<OrcaNotice>(OrcaNet.Write, OrcaNet.Read, onClient: OrcaNet.Receive);
        Vanguard2EwWiring.RegisterNet(ctx);
        Vanguard2OrdnanceWiring.RegisterNet(ctx);
        Vanguard2GroundWiring.RegisterNet(ctx);

        if (ctx.Net != null)
        {
            ctx.Net.ClientAuthenticated += VanguardNet.OnClientAuthenticated;
            ctx.Net.ClientAuthenticated += SkywellNet.OnClientAuthenticated;
            ctx.Net.ClientAuthenticated += RemoraNet.OnClientAuthenticated;
            ctx.Net.ClientAuthenticated += Sa74Net.OnClientAuthenticated;
        }

        ctx.AddSceneService<DronePilot>(60).Configure(net, droneControls);
        ctx.AddSceneService<DroneFlightView>(60);
        ctx.AddSceneService<DroneFlightHud>(60).Configure(droneControls);
        ctx.AddSceneService<DroneAirframeService>(60);
        DroneLinkService drones = ctx.AddSceneService<DroneLinkService>(60);
        drones.Configure(net);

        Action<UnitControlKind> onLocalUnitPossession = _ =>
        {
            DronePilot dp = DronePilot.Active;
            if (dp != null && dp.Current != null) dp.Release();
            else if (drones != null && drones.Piloting) drones.StopPiloting();
        };
        UnitControlState.LocalPossessionEntered += onLocalUnitPossession;

        AircraftCapabilityState.Skywell.Bind(
            skywell,
            () => skywellHud.Carried,
            () => skywellHud.Deployed,
            () => skywellHud.Stock,
            skywellHud.Toggle,
            () => skywellHud.PitAvailable,
            () => skywellHud.PitMode,
            skywellHud.SetPitMode,
            () => skywellHud.PitStationCount,
            skywellHud.PitStationAt,
            skywellHud.PitStationLabel,
            skywellHud.PitStationStatus,
            skywellHud.PrioritiseStation);
        AircraftCapabilityState.Drones.Bind(drones);

        var scopeGauges = new VanguardScopeGauges(drones);
        scopeGauges.Register();

        ctx.OnTeardown(() =>
        {
            if (ctx.Net != null)
            {
                ctx.Net.ClientAuthenticated -= VanguardNet.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= SkywellNet.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= RemoraNet.OnClientAuthenticated;
                ctx.Net.ClientAuthenticated -= Sa74Net.OnClientAuthenticated;
            }
            AircraftCapabilityState.Skywell.Unbind();
            AircraftCapabilityState.Drones.Unbind();
            UnitControlState.LocalPossessionEntered -= onLocalUnitPossession;
            scopeGauges.Unregister();
            ThreatScan.Clear();
            SkywellBoard.Clear();
            SkywellStations.Clear();
            Vanguard2EwWiring.OnTeardown(ctx);
            Vanguard2OrdnanceWiring.OnTeardown(ctx);
            Vanguard2GroundWiring.OnTeardown(ctx);
            ApogeeStore.Reset();
            VanguardLabels.Reset();
            VanguardWarheadFx.Reset();
        });
    }
}
