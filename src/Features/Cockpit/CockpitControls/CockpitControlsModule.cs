using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.CockpitControls.Configuration;
using BoscaliSummer.Features.CockpitControls.Patches;
using BoscaliSummer.Features.CockpitControls.Presentation;
using BoscaliSummer.Features.CockpitControls.Runtime;

namespace BoscaliSummer.Features.CockpitControls
{
    internal sealed class CockpitControlsModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("cockpit", "Cockpit");
        private static readonly Type[] Patches =
        {
            typeof(RadialMenuLifecyclePatches),
            typeof(MenuCancelSwallowPatch),
            typeof(ChaffNextPatch),
            typeof(ChaffTriggerPatch),
            typeof(ChaffActivePatch),
            typeof(FlareLookPatch),
            typeof(CinematicViewPatch)
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            CockpitControlsSettings settings = context.Settings.CockpitControls;
            context.AddSceneService<AceRadialMenuUi>(50).Configure(settings);
            context.AddClientKey("MENU KEY", "The key that opens the interaction menu: hold it and point, or tap it to keep the menu open.",
                settings.AceRadialKey);
            context.AddClientSetting("CONTROLLER", "PAD OPENS C MENU",
                "The gamepad / HOTAS Radial Menu button opens the Boscali interaction menu instead of the game's wheel. " +
                "Other mods' entries on the game's wheel are then out of reach.",
                settings.OnRadialBinding);
            context.AddClientKey("CHAFF KEY", "A key that pops one chaff salvo.", settings.ChaffKey);
            context.AddSceneService<LandingLight>(51);
            context.AddSceneService<ChaffDispenser>(51).Configure(settings);
            CinematicViewPatch.Setting = settings.CinematicCamera;
            context.OnTeardown(() => CinematicViewPatch.Setting = null);
            CockpitStateProbe.Initialise();
            context.Logger.LogInfo("Interaction menu on " + (settings.OnRadialBinding.Value ? "the Radial Menu binding" : "its own key only") + ", extra key=" + settings.AceRadialKey.Value);
        }
    }
}
