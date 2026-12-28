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
    ];

    public override void Install(ModuleContext ctx)
    {
        ctx.BindState(SharedAirframeHooks.RegisterAll, () =>
        {
            AirframeHookRegistry.Clear();
            FactionCatalog.Reset();
            AirframePrefabBank.DestroyBank();
        });

        ctx.BindPort(UnitCockpitState.CockpitSlot, new GroundCockpitProvider());

        ConfigEntry<KeyCode> pageKey = ctx.Settings("Displays").Key(
            "PageKey", KeyCode.Backslash,
            "Turns the page of the cockpit display you look at, in every aircraft of the mod.",
            "COCKPIT DISPLAY PAGE",
            "Look at a display in the cockpit and tap to turn its page. The tabs at its lower edge show what it holds.",
            onPrompt: false);
        ctx.BindState(() => CockpitGlass.PageKey = () => pageKey.Value, () => CockpitGlass.PageKey = null);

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
            AircraftThrustFx.ReleaseCachedAssets();
            CockpitScreenTextures.DisposeAll();
            DroneAirframeTemplate.Reset();
            GroundTemplates.Reset();
        });
    }
}
