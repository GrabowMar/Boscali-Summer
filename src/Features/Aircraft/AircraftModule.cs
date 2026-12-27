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

internal sealed class AircraftModule : BoscaliExtension
{
    internal static ManualLogSource Log { get; private set; }

    // Vanguard weapons live in the content pack; without it their patches and services would chase missing definitions.
    private static bool HasVanguard => ContentPack.Present;

    public override string Id => "aircraft";
    public override string DisplayName => "Aircraft & Vanguard";

    public override ModuleMetadata[] SubSystems
    {
        get
        {
            var list = new List<ModuleMetadata>(16)
            {
                Subsystem("megaplane", "KY-44 Groza"),
                Subsystem("nightjar", "XF-72 Nightjar"),
                Subsystem("gigafly", "GIGAFLY"),
                Subsystem("skylark", "VS-4 Skylark"),
                Subsystem("sv78", "SV-78 Shearwater"),
                Subsystem("rh68", "RH-68 Sparrowhawk"),
                Subsystem("kr37", "KR-37 Rosomakha"),
                Subsystem("hx42", "HX-42 Lingfeng"),
                Subsystem("cb43", "CB-43 Petrel"),
                Subsystem(Vx77Domain.Subsystem, "VX-77 Stargazer"),
                Subsystem(Ch56Domain.Subsystem, "CH-56 Condor"),
                Subsystem(Fs76Domain.Subsystem, "FS-76 Black Kite"),
                Subsystem(PalagliderDomain.Subsystem, "Palaglider"),
                Subsystem(GroundSpecs.Subsystem, "Ground vehicles"),
            };
            if (HasVanguard) list.Add(Subsystem("vanguard", "Vanguard weapons"));
            list.Add(Subsystem(AircraftTuning.ModuleId, "Aircraft tuning parts"));
            return list.ToArray();
        }
    }

    public override Type[] PatchTypes
    {
        get
        {
            var types = new List<Type>(64)
            {
                // Airframe catalogue, hangars & O(1) shared AirframeHookRegistry dispatchers
                typeof(AirframesEncyclopediaPatch),
                typeof(GigaflyPrefabRegistrationPatch),
                typeof(AirframesGameVersionPatch),
                typeof(AirframesHangarAvailabilityPatch),
                typeof(AirframesSupplyPatch),
                typeof(SharedAirframeAeroInitializePatch),
                typeof(SharedAirframeComplexPhysicsPatch),
                typeof(SharedAirframeSpawnWeaponsPatch),
                typeof(SharedAirframeControlsFilterPatch),
                typeof(SharedAirframeModeButtonPatch),
                typeof(SharedAirframeGearBreakPatch),
                typeof(SharedAirframeSilentRunningPatch),
                typeof(SharedAirframeElectricFuelPatch),
                typeof(SharedAirframeStatusInitializePatch),
                typeof(SharedAirframeAiLoadoutPatch),
                typeof(SharedAirframeGunFirePatch),
                typeof(SharedAirframeFilterInputsPatch),
                typeof(SharedAirframeLoadoutMenuPatch),
                typeof(SharedAirframeLoadoutDropdownPatch),
                typeof(SharedAirframeTurbojetFixedUpdatePatch),
                typeof(SharedAirframeLiveryPatch),
                typeof(SharedAirframeStatusReportPatch),
                typeof(SharedAirframeNozzleGaugePatch),
                typeof(SharedAirframeNozzleCaptionPatch),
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
                typeof(NightjarTankEffectsPatch),
                typeof(NightjarTankFirePatch),
                typeof(NightjarDetachPatch),
                typeof(NightjarMassPatch),

                // KY-44 Groza (Megaplane) & Palaglider
                typeof(MegaplaneAeroInitializePatch),
                typeof(MegaplanePhysicsLodPatch),
                typeof(MegaplaneSimplePhysicsBreakGuardPatch),
                typeof(MegaplaneParentDetachPatch),
                typeof(MegaplaneShockwaveBreakGuardPatch),
                typeof(MegaplaneFragTracePatch),
                typeof(PalagliderPhysicsPatch),
                typeof(PalagliderSeatPatch),
                typeof(PalagliderStockPatch),
                typeof(PalagliderJumpPatch),
                typeof(PalagliderMapPatch),
                typeof(MegaplaneMassPatch),
                typeof(MegaplaneSelfHitPatch),
                typeof(MegaplaneTurretPatch),
                typeof(MegaplaneCargoSpawnCorridorPatch),
                typeof(MegaplaneLoadoutPatch),
                typeof(MegaplaneSavedLoadoutPatch),
                typeof(MegaplaneCargoStationPatch),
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

                // HX-42 Lingfeng
                typeof(Hx42FlyByWirePatch),
                typeof(Hx42CoilgunBulletAddPatch),
                typeof(Hx42CoilgunTrajectoryPatch),

                // CH-56 Condor & FS-76 Black Kite
                typeof(Ch56RotorPhysicsPatch),
                typeof(Ch56HardpointBlockedPatch),
                typeof(Ch56PhysicalRpmGaugePatch),
                typeof(Ch56LegacyRpmGaugePatch),
                typeof(Ch56EngineTelemetryPatch),
                typeof(Ch56SwashRotorCheckCollisionsPatch),
                typeof(Fs76BayLaunchPatch),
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
                    typeof(VanguardWeaponRegisterPatch),
                    typeof(AegisCountermeasureOrderPatch),
                    typeof(AegisCountermeasureRemovalPatch),
                    typeof(AegisCountermeasureRearmPatch),
                    typeof(AegisIndicatorPatch),
                    typeof(Countermeasure3dPatch),
                    typeof(AegisCombatHudPatch),
                    typeof(AegisFinsPatch),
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
        ctx.BindState(() => Log = ctx.Logger, () => Log = null);
        ctx.BindState(SharedAirframeHooks.RegisterAll, () =>
        {
            AirframeHookRegistry.Clear();
            FactionCatalog.Reset();
            AirframePrefabBank.DestroyBank();
        });

        // Settings
        ctx.BindState(() => MegaplaneSettings.Current = new MegaplaneSettings(ctx.Settings("Megaplane")), () => MegaplaneSettings.Current = null);
        ctx.BindState(() => Hx42Settings.Current = new Hx42Settings(ctx.Settings("HX42")), () => Hx42Settings.Current = null);
        ctx.BindState(() => Ch56Settings.Current = new Ch56Settings(ctx.Settings("CH56")), () => Ch56Settings.Current = null);

        // Native hangar menu extension & tuning parts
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
        ctx.BindState(
            () => AircraftCapabilityState.Aoa.Bind(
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
                () => { if (aoaController != null) aoaController.ToggleOverride(); }),
            () =>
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
        ctx.BindState(
            () =>
            {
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
            },
            () =>
            {
                AircraftCapabilityState.CarrierBay.Unbind();
                AircraftCapabilityState.Groza.Unbind();
                AircraftCapabilityState.TargetCycle.Unbind();
                MegaplaneTargetCycle.ClearPending();
                MegaplanePreviewPatch.ClearDisplaced();
            });
        ctx.AddSceneService<MegaplaneNet>(55);
        ctx.AddNetMessage<MegaplaneStateMessage>(MegaplaneWire.WriteState, MegaplaneWire.ReadState, onClient: MegaplaneNet.ReceiveState);
        ctx.AddNetMessage<MegaplaneAskMessage>(MegaplaneWire.WriteAsk, MegaplaneWire.ReadAsk, onServer: MegaplaneNet.ReceiveAsk);
        ctx.AddNetMessage<MegaplaneDamageSeed>(MegaplaneDamageSeed.Write, MegaplaneDamageSeed.Read, onClient: MegaplaneNet.ReceiveDamage);
        ctx.BindPeerAuth(MegaplaneNet.OnClientAuthenticated);
        ctx.BindPeerDisconnect(MegaplaneNet.OnPeerDisconnected);
        ctx.AddNetMessage<TuningKitMessage>(TuningNet.Write, TuningNet.Read, onServer: TuningNet.FromOwner, onClient: TuningNet.FromHost);
        ctx.BindPeerAuth(TuningNet.Replay);
        if (!UnityEngine.Application.isBatchMode) ctx.AddSceneService<MegaplaneOperationsHud>(57);

        // XF-72 Nightjar & custom camera keys
        Predicate<Aircraft> orbitalCapable = a => a != null && a.definition != null && a.definition.jsonKey == NightjarTemplate.Key;
        Predicate<Aircraft> orbitalBooster = a => orbitalCapable(a) && NightjarBooster.IsFitted(a);
        Func<Aircraft, UnityEngine.KeyCode> ownView = a => a == null || a.definition == null ? UnityEngine.KeyCode.None
            : a.definition.jsonKey == Ch56Domain.JsonKey && Ch56Settings.Current != null ? Ch56Settings.Current.CraneViewKey.Value
            : MegaplaneTemplate.Is(a) && MegaplaneSettings.Current != null && CameraStateManager.cameraMode == CameraMode.cockpit
                ? MegaplaneSettings.Current.BridgeViewKey.Value : UnityEngine.KeyCode.None;
        ctx.BindState(
            () =>
            {
                AircraftCapabilityState.OrbitalCapableProvider = orbitalCapable;
                AircraftCapabilityState.OrbitalBoosterFittedProvider = orbitalBooster;
                AircraftCapabilityState.IsOrbitalSortie = orbitalBooster;
                AircraftCapabilityState.OwnViewKey = ownView;
            },
            () =>
            {
                if (AircraftCapabilityState.OrbitalCapableProvider == orbitalCapable) AircraftCapabilityState.OrbitalCapableProvider = null;
                if (AircraftCapabilityState.OrbitalBoosterFittedProvider == orbitalBooster) AircraftCapabilityState.OrbitalBoosterFittedProvider = null;
                if (AircraftCapabilityState.IsOrbitalSortie == orbitalBooster) AircraftCapabilityState.IsOrbitalSortie = null;
                if (AircraftCapabilityState.OwnViewKey == ownView) AircraftCapabilityState.OwnViewKey = null;
            });
        ctx.AddNetMessage<NightjarCloakState>(NightjarCloakNet.Write, NightjarCloakNet.Read, onClient: NightjarCloakNet.Receive);

        // GIGAFLY
        if (!UnityEngine.Application.isBatchMode) ctx.AddClientEffect(ctx.AddSceneService<GigaflyAtmosphere>(58));

        // VS-4 Skylark
        SkylarkControl skylarkControl = ctx.AddSceneService<SkylarkControl>(80);
        SkylarkNet.Register(ctx, 81);
        Func<Aircraft, bool> platform = a => MissionProfile.AllowsModule("skylark") &&
            a != null && a.definition != null && a.definition.jsonKey == SkylarkTemplate.Key && !a.disabled &&
            a.TryGetComponent(out SkylarkMast mast) && mast.Deployed;
        ctx.BindState(
            () =>
            {
                AircraftCapabilityState.Skylark.Bind(
                    () => MissionProfile.AllowsModule("skylark") && skylarkControl != null && skylarkControl.Active,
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
                CommandPlatform.Provider = platform;
            },
            () =>
            {
                AircraftCapabilityState.Skylark.Unbind();
                ScopeBus.UnregisterGauge("drive", SkylarkDrive.ReadGauge);
                if (CommandPlatform.Provider == platform) CommandPlatform.Provider = null;
            });

        // SV-78 Shearwater
        Sv78Control sv78Control = ctx.AddSceneService<Sv78Control>(82);
        Sv78Net.Register(ctx, 83);
        ctx.BindState(
            () => AircraftCapabilityState.Sv78.Bind(
                () => MissionProfile.AllowsModule(Sv78Template.Subsystem) && sv78Control != null && sv78Control.Active,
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
                sv78Control.ToggleTfrNoe),
            AircraftCapabilityState.Sv78.Unbind);

        // RH-68 Sparrowhawk
        Rh68Control rh68Control = ctx.AddSceneService<Rh68Control>(83);
        Rh68Net.Register(ctx, 84);
        ctx.BindState(
            () =>
            {
                ScopeBus.RegisterGauge("rh68-drive", Rh68Propulsion.ReadGauge);
                AircraftCapabilityState.Rh68.Bind(
                    () => MissionProfile.AllowsModule(Rh68Template.Subsystem) && rh68Control != null && rh68Control.Active,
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
            },
            () =>
            {
                AircraftCapabilityState.Rh68.Unbind();
                ScopeBus.UnregisterGauge("rh68-drive", Rh68Propulsion.ReadGauge);
            });

        // KR-37 Rosomakha
        Kr37Net.Register(ctx, 82);
        Func<Kr37Propulsion> localKr37 = () =>
        {
            if (!MissionProfile.AllowsModule(Kr37Template.Subsystem)) return null;
            if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft ac, allowEjected: true) || !Kr37Template.Is(ac)) return null;
            return ac.GetComponent<Kr37Propulsion>();
        };
        ctx.BindState(
            () => AircraftCapabilityState.Kr37.Bind(
                () => localKr37() != null,
                () => { Kr37Propulsion p = localKr37(); return p != null && p.WingFolded; },
                () => { Kr37Propulsion p = localKr37(); return p != null ? p.WingFoldBlockedReason : null; },
                () => { Kr37Propulsion p = localKr37(); if (p != null) p.ToggleWingFold(); },
                () => { Kr37Propulsion p = localKr37(); return p != null && p.VerticalSelected; },
                () => { Kr37Propulsion p = localKr37(); return p != null && p.VectoringBlocked; },
                () => { Kr37Propulsion p = localKr37(); if (p != null) p.ToggleVectoring(); }),
            AircraftCapabilityState.Kr37.Unbind);

        // HX-42 Lingfeng
        Hx42Net.Register(ctx, 84);
        if (!UnityEngine.Application.isBatchMode) ctx.AddSceneService<Hx42CoffinHudOverlay>(85);

        // CB-43 Petrel
        Cb43Net.Register(ctx, 85);
        Func<Cb43Systems> localCb43 = () =>
        {
            if (!MissionProfile.AllowsModule(Cb43Template.Subsystem)) return null;
            if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft ac, allowEjected: true) || !Cb43Template.Is(ac)) return null;
            return ac.GetComponent<Cb43Systems>();
        };
        ctx.BindState(
            () => AircraftCapabilityState.Cb43.Bind(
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
                () => { Cb43Systems s = localCb43(); if (s != null) s.ToggleDircm(); }),
            AircraftCapabilityState.Cb43.Unbind);

        // Palaglider, CH-56 Condor & DLV-2 Sokolnik drone launcher
        PalagliderJumpNet.Configure(ctx.Net);
        ctx.AddNetMessage<PalagliderStick>(PalagliderJumpNet.Write, PalagliderJumpNet.Read, onServer: PalagliderJumpNet.Receive);
        ctx.BindPeerDisconnect(PalagliderJumpNet.OnPeerDisconnected);
        Ch56Net.Register(ctx, 86);
        DroneRailNet.Register(ctx, 87);

        // SkylarkTemplate, MegaplaneTemplate (Groza) and ContentPack persist by design: Encyclopedia.AfterLoad registers them once.
        ctx.OnTeardown(() =>
        {
            NightjarTemplate.Reset();
            GigaflyTemplate.Reset();
            PalagliderTemplate.Reset();
            PalagliderJumpNet.Reset();
            SkylarkDrive.ResetStatic();
            SkylarkFlightMode.ResetStatic();
            SkylarkAirframeMeshes.ClearOriginalMeshes();
            SkylarkControl.FansHeld = false;
            Sv78Template.Reset();
            Rh68Template.Reset();
            Kr37Template.Reset();
            Hx42Template.Reset();
            Cb43Template.Reset();
            Vx77Template.Reset();
            Ch56Template.Reset();
            Fs76Template.Reset();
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

        ctx.BindPeerAuth(VanguardNet.OnClientAuthenticated);
        ctx.BindPeerAuth(SkywellNet.OnClientAuthenticated);
        ctx.BindPeerAuth(RemoraNet.OnClientAuthenticated);
        ctx.BindPeerAuth(Sa74Net.OnClientAuthenticated);
        ctx.BindPeerDisconnect(VanguardNet.OnPeerDisconnected);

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
        var scopeGauges = new VanguardScopeGauges(drones);
        ctx.BindState(
            () =>
            {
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
                scopeGauges.Register();
            },
            () =>
            {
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
