using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Patches;
using BoscaliSummer.Features.Airframes.Presentation;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Installs the hangar's own aircraft screen with its pages (weapons, livery, tuning, setups, airfield), saved setups,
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
        typeof(HangarPickPatch),
        typeof(HangarCameraPatch),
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

        ConfigEntry<KeyCode> aoaOverrideKey = hangarSettings.Key(
            "AoaOverrideKey", KeyCode.LeftAlt,
            "Hold while airborne with the AOA Limiter & Paddle tuning part fitted to override the carefree AoA limiter for post-stall maneuvering.",
            "AOA PADDLE OVERRIDE",
            "Hold in flight to engage FCS Paddle Override when the AOA Limiter & Paddle tuning part is fitted (also toggleable in the C flight menu).");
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
