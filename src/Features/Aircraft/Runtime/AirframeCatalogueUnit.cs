using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class AirframeCatalogueUnit : ExtensionUnit
{
    public override string UnitId => "airframe-catalogue";

    public override Type[] PatchTypes =>
    [
        // Airframe catalogue, hangars & O(1) shared AirframeHookRegistry dispatchers
        typeof(AirframesEncyclopediaPatch),
        typeof(GigaflyPrefabRegistrationPatch),
        typeof(AirframesHangarAvailabilityPatch),
        typeof(AirframesSupplyPatch),
        typeof(CarriedUnitGroundArtPatch),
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
        typeof(SharedAirframeScatterPatch),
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
        // HC-90 Albatross (simplePhysics lock, break/shockwave/mass/air-start guards & WingAngleGauge guard)
        typeof(Hc90PhysicsLodPatch),
        typeof(Hc90SimplePhysicsBreakGuardPatch),
        typeof(Hc90ParentDetachPatch),
        typeof(Hc90ShockwaveBreakGuardPatch),
        typeof(Hc90MassPatch),
        typeof(Hc90LaunchInterlockPatch),
        typeof(Hc90HangarAirStartPatch),
        typeof(Hc90WingAngleGaugeInitPatch),
        typeof(Hc90WingAngleGaugeRefreshPatch),
        typeof(Hc90PhysicalWingAngleGaugePatch),
        typeof(Hc90StatusGaugesRefreshPatch),
        typeof(Hc90TurretPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        ctx.BindState(
            () =>
            {
                SharedAirframeHooks.RegisterAll();
                MissionProfile.Changed += AirframesHangarAvailabilityPatch.InvalidateCache;
                AirframesHangarAvailabilityPatch.InvalidateCache();
                MenuReturnCleanup.Register("aircraft.pilot-clothing", ClearPilotClothing, order: 10);
                MenuReturnCleanup.Register("aircraft.ground-art", GroundArt.ReleaseTextures, order: 35);
                MenuReturnCleanup.Register("aircraft.internals-maps", AirframeInternals.ReleaseLoadedMaps, order: 40);
            },
            () =>
            {
                MenuReturnCleanup.Unregister("aircraft.pilot-clothing");
                MenuReturnCleanup.Unregister("aircraft.ground-art");
                MenuReturnCleanup.Unregister("aircraft.internals-maps");
                MissionProfile.Changed -= AirframesHangarAvailabilityPatch.InvalidateCache;
                AirframesHangarAvailabilityPatch.InvalidateCache();
                AirframeHookRegistry.Clear();
                FactionCatalog.Reset();
            });

        ctx.BindPort(UnitCockpitState.CockpitSlot, new GroundCockpitProvider());
        ctx.BindPort(Ex3ControlState.Slot, Ex3Runtime.Instance);
        ctx.BindPort<Sa74ControlState.OrbitalDropHandler>(Sa74ControlState.OrbitalDropSlot, GroundOd14Controller.DropFromOrbit);
        Ex3Net.Register(ctx);

        ConfigEntry<KeyCode> pageKey = ctx.Settings("Displays").Key(
            "PageKey", KeyCode.Backslash,
            "Turns the page of the cockpit display you look at, in every aircraft of the mod.",
            "COCKPIT DISPLAY PAGE",
            "Look at a display in the cockpit and tap to turn its page. The tabs at its lower edge show what it holds.",
            onPrompt: false);
        ctx.BindState(() => CockpitGlass.PageKey = () => pageKey.Value, () => CockpitGlass.PageKey = null);

        ctx.OnTeardown(() =>
        {
            PalagliderJumpNet.Reset();
            SkylarkDrive.ResetStatic();
            SkylarkFlightMode.ResetStatic();
            SkylarkAirframeMeshes.ClearOriginalMeshes();
            SkylarkControl.FansHeld = false;
            Ex3Runtime.Reset();
        });

        // Encyclopedia.AfterLoad registers the aircraft once, when the game starts, so a mission that switches this module off
        // must not destroy them. SkylarkTemplate, MegaplaneTemplate (Groza) and ContentPack are never destroyed at all.
        // The prefab bank goes last: it holds what the templates release.
        ctx.OnShutdown(() =>
        {
            NightjarTemplate.Reset();
            GigaflyTemplate.Reset();
            BoscalloonTemplate.Reset(); // before the Palaglider, which frees the meshes both keep
            PalagliderTemplate.Reset();
            Sv78Template.Reset();
            Rh68Template.Reset();
            Km24Template.Reset();
            Kr37Template.Reset();
            Hx42Template.Reset();
            Qv7Template.Reset();
            Cb43Template.Reset();
            Vx77Template.Reset();
            Uc48Template.Reset();
            Fs9Template.Reset();
            Tr59Template.Reset();
            Ch56Template.Reset();
            Uh14Template.Reset();
            Fs76Template.Reset();
            Jf45Template.Reset();
            Kr41Template.Reset();
            Sf92Template.Reset();
            Ff12Template.Reset();
            Fs83Template.Reset();
            Fs83dTemplate.Reset();
            Hc90Template.Reset();
            Kr77Template.Reset();
            Sb91Template.Reset();
            AircraftThrustFx.ReleaseCachedAssets();
            CockpitScreenTextures.DisposeAll();
            DroneAirframeTemplate.Reset();
            GroundTemplates.Reset();
            AirframeInternals.ReleaseAllInternalsBundles();
            AirframeLights.Release(keepSharedLenses: SkylarkTemplate.Definition != null);
            AirframePrefabBank.DestroyBank();
        });
    }

    private static void ClearPilotClothing()
    {
        PalagliderVisuals.ClearPilotClothing();
        BoscalloonVisuals.ClearPilotClothing();
    }
}
