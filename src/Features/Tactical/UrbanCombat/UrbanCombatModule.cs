using System;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.UrbanCombat.Domain;
using BoscaliSummer.Features.UrbanCombat.Networking;
using BoscaliSummer.Features.UrbanCombat.Patches;
using BoscaliSummer.Features.UrbanCombat.Presentation;
using BoscaliSummer.Features.UrbanCombat.Runtime;
using BoscaliSummer.Features.UrbanCombat.Visuals;
using BoscaliSummer.Features.UrbanCombat.Visuals.Warzone;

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
            typeof(StrongpointClientGuardPatch),
            typeof(DestroyCommandGuardPatch),
            typeof(ShellDestructPatch),
            typeof(StrikeSuppressionBlastPatch),
            typeof(PinnedNestGunPatch),
            typeof(WarzoneBlastPatch)
        };

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            Plugin.Logger.LogInfo("[Urban Combat] Rooftop nests: native MG/AT/23mm AA; 49-position roof search with native collider fallback; local sandbags/flags; maximum 6 per zone, 96 total. Loaded definitions are required at spawn.");
            ZoneGarrisonManager garrisons = context.AddSceneService<ZoneGarrisonManager>(30);
            garrisons.Configure(context.Settings.UrbanCombat, context.Settings.Diagnostics);
            AirAssaultController assault = context.AddSceneService<AirAssaultController>(31);
            assault.Configure(context.Settings.UrbanCombat);
            context.AddService<IAirAssaultObservation>(assault);
            context.AddService<IAirAssaultOrders>(context.AddSceneService<AirAssaultNet>(33));
            context.AddService<ILandingZone>(context.AddSceneService<LandingZoneNet>(35));
            context.AddSceneService<LandingZoneCue>(36);
            context.AddSceneService<UrbanSiegeMapLayer>(37);
            context.AddSceneService<UrbanSiegeHudLine>(38);
            BaseDefenseAlarmService alarm = context.AddSceneService<BaseDefenseAlarmService>(32);
            context.AddSceneService<WarzoneDressingService>(34).Configure(context.Settings.UrbanCombat);
            UrbanBattleDirector warzone = context.AddSceneService<UrbanBattleDirector>(39);
            warzone.Configure(context.Settings.UrbanCombat);
            context.AddClientEffect(warzone);
            context.AddService<IBuildingOccupancy>(garrisons);
            context.AddService<IZoneFortificationService>(garrisons);
            context.AddService<IBaseDefenseAlarmService>(alarm);
            context.AddService<IUrbanSiegeView>(alarm);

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
                    "Overall urban siege strength; 0 is vanilla capture pacing everywhere.", 0.25f)
                .Toggle(6, context.Settings.UrbanCombat.StrikeSuppression, "STRIKE SUPPRESSION",
                    "Bombs, rockets and cannon near an enemy rooftop nest pin it: pinned guns stop, breaches finish faster and the siege floor drops while it recovers."));

            context.AddClientChoice(
                "WORLD FX",
                "URBAN BATTLES",
                "GPU-instanced infantry squads, street firefights and tracers around garrisoned cities. Capped by overall FX quality.",
                context.Settings.UrbanCombat.WarzoneVisuals,
                new[] { "OFF", "LOW", "MEDIUM", "HIGH" },
                null,
                null,
                new[] { UrbanWarzoneLevel.Off, UrbanWarzoneLevel.Low, UrbanWarzoneLevel.Medium, UrbanWarzoneLevel.High });
            context.AddClientSetting("WORLD FX", "BATTLE AUDIO",
                "Distant small-arms crackle and firefight ambience for the two nearest hot urban zones.",
                context.Settings.UrbanCombat.WarzoneAudio, null, null);
            context.AddClientSetting("WORLD FX", "DOWNED SOLDIERS",
                "Soldiers caught in blasts are thrown and stay down briefly; off removes hit figures in dust.",
                context.Settings.UrbanCombat.WarzoneCasualties, null, null);
        }
    }
}
