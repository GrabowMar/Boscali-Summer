using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Installs the hangar's own aircraft screen with its pages (ground and naval units, weapons, cargo, livery, tuning, setups, airfield), saved setups,
/// tuning parts at spawn and the AoA paddle override key.
/// </summary>
internal sealed class HangarAndTuningUnit : ExtensionUnit
{
    public override string UnitId => "hangar-and-tuning";

    public override Type[] PatchTypes =>
    [
        // Native hangar tools & tuning parts (Hx42GlocPatch runs before TuningGlocPatch so CGS scales reclined seat rate)
        typeof(HangarMenuPatch),
        typeof(HiredPaintPatch),
        typeof(HangarPreviewPatch),
        typeof(HangarRefreshPatch),
        typeof(HangarCameraPatch),
        typeof(HangarLeavePatch),
        typeof(HangarRecallPatch),
        typeof(TuningSpawnPatch),
        typeof(Hx42GlocPatch),
        typeof(TuningGlocPatch),
        typeof(AoaFlyByWirePatch),
        typeof(NozzleGauge3dPatch),
    ];

    public override void Install(ModuleContext ctx)
    {
        SettingsSection hangarSettings = ctx.Settings("Hangar");
        HangarConsole.Enabled = hangarSettings.ClientToggle("LoadoutTools", true,
            "Show the new aircraft screen with saved setups, tuning, livery pictures and the airfield map, and reopen it on your last aircraft and setup. Off brings back the game's own menu.",
            MfdStrings.Hangar.SettingLoadoutToolsTitle, MfdStrings.Hangar.SettingLoadoutToolsHelp,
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

        ctx.AddHangarPage(new HangarPageEntry("aircraft", 10, AvIcon.Plane, MfdStrings.Hangar.PageAircraft, MfdStrings.Hangar.PageAircraftHelp, () => new HangarAircraftPage()));
        ctx.AddHangarPage(new HangarPageEntry("ground", 12, AvIcon.Tank, MfdStrings.Hangar.PageGround, MfdStrings.Hangar.PageGroundHelp, () => new HangarSurfacePage(false), () => UnitControlState.Available));
        ctx.AddHangarPage(new HangarPageEntry("naval", 14, AvIcon.Anchor, MfdStrings.Hangar.PageNaval, MfdStrings.Hangar.PageNavalHelp, () => new HangarSurfacePage(true), () => UnitControlState.Available));
        ctx.AddHangarPage(new HangarPageEntry("weapons", 20, AvIcon.Missile, MfdStrings.Hangar.PageWeapons, MfdStrings.Hangar.PageWeaponsHelp, () => new HangarWeaponsPage()));
        ctx.AddHangarPage(new HangarPageEntry("cargo", 25, AvIcon.Truck, MfdStrings.Hangar.PageCargo, MfdStrings.Hangar.PageCargoHelp, () => new HangarCargoPage(), HangarConsole.TakesCargo));
        ctx.AddHangarPage(new HangarPageEntry("livery", 30, AvIcon.Livery, MfdStrings.Hangar.PageLivery, MfdStrings.Hangar.PageLiveryHelp, () => new HangarLiveryPage()));
        ctx.AddHangarPage(new HangarPageEntry("tuning", 40, AvIcon.Wrench, MfdStrings.Hangar.PageTuning, MfdStrings.Hangar.PageTuningHelp, () => new HangarTuningPage()));
        ctx.AddHangarPage(new HangarPageEntry("setups", 50, AvIcon.Bookmark, MfdStrings.Hangar.PageSetups, MfdStrings.Hangar.PageSetupsHelp, () => new HangarSetupsPage()));
        ctx.AddHangarPage(new HangarPageEntry("airfield", 60, AvIcon.Runway, MfdStrings.Hangar.PageAirfield, MfdStrings.Hangar.PageAirfieldHelp, () => new HangarAirfieldPage()));

        ConfigEntry<KeyCode> aoaOverrideKey = hangarSettings.Key(
            "AoaOverrideKey", KeyCode.LeftAlt,
            "Hold while airborne with the AoA override paddle switch fitted to override the carefree AoA limiter for post-stall maneuvering.",
            MfdStrings.Hangar.SettingAoaOverrideTitle,
            MfdStrings.Hangar.SettingAoaOverrideHelp);
        AoaLimiterController aoaController = ctx.AddSceneService<AoaLimiterController>(52);
        aoaController.Configure(aoaOverrideKey);

        ctx.OnTeardown(() =>
        {
            HangarConsole.CloseAll();
            HangarConsole.Enabled = null;
            HangarConsole.SavedPresets = null;
            HangarConsole.LastAircraft = HangarConsole.LastSetups = HangarAircraftPage.Favourites = null;
            HangarConsole.ForgetSession();
            AircraftTuning.Reset();
        });
        ctx.BindPort(AircraftCapabilityState.AoaSlot, new AoaCapabilityAdapter(aoaController));
    }

    private sealed class AoaCapabilityAdapter : IAoaCapabilityPort
    {
        private readonly AoaLimiterController controller;

        public AoaCapabilityAdapter(AoaLimiterController controller) => this.controller = controller;

        public bool Fitted => controller != null && controller.Fitted;
        public bool OverrideEngaged => controller != null && controller.OverrideEngaged;
        public bool OverrideLatched => controller != null && controller.OverrideLatched;
        public string KeyLabel => controller != null ? controller.KeyLabel : AircraftTuning.AoaOverrideKeyLabel;

        public bool TryRead(out AoaTelemetry telemetry)
        {
            if (controller != null) return controller.TryReadTelemetry(out telemetry);
            telemetry = default;
            return false;
        }

        public void ToggleOverride()
        {
            if (controller != null) controller.ToggleOverride();
        }
    }
}
