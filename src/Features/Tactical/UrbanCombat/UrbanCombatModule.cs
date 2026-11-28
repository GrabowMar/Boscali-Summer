using System;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.UrbanCombat.Networking;
using BoscaliSummer.Features.UrbanCombat.Patches;
using BoscaliSummer.Features.UrbanCombat.Runtime;
using BoscaliSummer.Features.UrbanCombat.Visuals;

namespace BoscaliSummer.Features.UrbanCombat
{
    internal sealed class UrbanCombatModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("urban-combat", "Urban combat");
        private static readonly Type[] Patches =
        {
            typeof(AirbaseCapturePatch),
            typeof(GarrisonClientVisualPatch),
            typeof(MountedTroopsFirePatch),
            typeof(UrbanDefensePatch),
            typeof(SiegeFloorPatch),
            typeof(UrbanArmorPatch),
            typeof(ShellDamagePatch),
            typeof(StrongpointDamagePatch),
            typeof(ShellShockwavePatch),
            typeof(StrongpointClientGuardPatch),
            typeof(DestroyCommandGuardPatch),
            typeof(ShellDestructPatch)
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            Plugin.Logger.LogInfo($"[Air Assault] Troop accounting capability: {AirAssaultController.TroopAccountingAvailable}");
            Plugin.Logger.LogInfo("[Urban Combat] Rooftop nests: native MG/AT/23mm AA; 49-position roof search with native collider fallback; local sandbags/flags; maximum 6 per zone, 96 total. Loaded definitions are required at spawn.");
            ZoneGarrisonManager garrisons = context.AddSceneService<ZoneGarrisonManager>(30);
            garrisons.Configure(context.Settings.UrbanCombat, context.Settings.Diagnostics);
            AirAssaultController assault = context.AddSceneService<AirAssaultController>(31);
            assault.Configure(context.Settings.UrbanCombat);
            context.AddService<IAirAssaultObservation>(assault);
            context.AddService<IAirAssaultOrders>(context.AddSceneService<AirAssaultNet>(33));
            context.AddService<ILandingZone>(context.AddSceneService<LandingZoneNet>(35));
            context.AddSceneService<LandingZoneCue>(36);
            BaseDefenseAlarmService alarm = context.AddSceneService<BaseDefenseAlarmService>(32);
            context.AddSceneService<WarzoneDressingService>(34).Configure(context.Settings.UrbanCombat);
            context.AddService<IBuildingOccupancy>(garrisons);
            context.AddService<IZoneFortificationService>(garrisons);
            context.AddService<IBaseDefenseAlarmService>(alarm);

            context.AddHostSettings(new HostSettingsTable("URBAN COMBAT")
                .Toggle(1, context.Settings.UrbanCombat.GarrisonsEnabled, "ZONE GARRISONS",
                    "Occupied buildings near owned airbases become defensive positions; the Zone Fortification support action needs this on.")
                .Number(5, context.Settings.UrbanCombat.AirDefenseCampsPerZone, "AA CAMPS PER ZONE",
                    "Infantry MANPADS/23mm camps dug in around every held airbase at mission start; applies from the next mission.", 1)
                .Number(4, context.Settings.UrbanCombat.GarrisonsPerZone, "NESTS PER ZONE",
                    "Base rooftop defenders for new zones; urban siege can add up to three, within the hard cap of six. Existing nests remain.", 1)
                .Toggle(2, context.Settings.UrbanCombat.SiegeEnabled, "URBAN SIEGE",
                    "Cities resist capture with their size and rooftop nests; control holds at the strongpoint floor until the nests fall.")
                .Number(3, context.Settings.UrbanCombat.SiegeDefenseScale, "SIEGE STRENGTH",
                    "Overall urban siege strength; 0 is vanilla capture pacing everywhere.", 0.25f));
        }
    }
}
