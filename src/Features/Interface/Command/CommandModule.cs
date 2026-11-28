using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;
using BoscaliSummer.Features.Command.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command
{
    internal sealed class CommandModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("command", "Avionics and tactical map");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => new[]
        {
            typeof(FactionMfdMergePatch),
            typeof(MfdRailPatch),
            typeof(MfdReliefMapCursorPatch),
            typeof(MfdReliefMapBoundsPatch),
            typeof(MfdReliefGridLabelsPatch),
            typeof(MfdReliefUnitIconPatch),
            typeof(MfdReliefAirbaseIconPatch),
            typeof(MfdReliefObjectivePatch),
            typeof(MfdReliefSelectedInfoPatch),
            typeof(ExclusionZoneCirclePatch),
            typeof(MfdScreenChromePatch),
            typeof(MfdSinglePanelPatch),
            typeof(DynamicMapMaximizePatch),
            typeof(DynamicMapMinimizePatch),
            typeof(MapControlsPanelGuardPatch),
            typeof(MapBoxIconClickGuardPatch),
            typeof(MapCursorPanelGuardPatch),
            typeof(GridLabelsPatch),
            typeof(TacticalLogFeedPatch),
            typeof(TacticalLogKillPatch)
        };

        public void Install(ModuleContext context)
        {
            CommandSettingsScope.Bind(context);
            AvUiSound.Volume = context.Settings.Command.UiSoundVolume.Value;
            AvUiSound.Recorded = name => BoscaliSummer.Core.Fx.SfxClips.Get(name);
            AvUiSound.Route = source => { if (SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.InterfaceMixer; };

            AvConsole.KeyName = code => MfdRailCatalog.For(code).Name;
            AvConsole.PressKey = code => MfdRail.Open(code) || (code == MfdSlots.Drones && DroneMfdPanel.OpenBezel());
            context.AddSceneService<AvionicsSettingsBridge>(48).Configure(context.Settings.Command);
            TargetPresetRuntime.Configure(context.Settings.Command);
            context.AddSceneService<TargetPresetHotkeys>(49).Configure(context.Settings.Command);
            context.AddClientKey("TGT PRESET 1", "Applies TGT quick slot 1.", context.Settings.Command.TargetPresetKey1, false);
            context.AddClientKey("TGT PRESET 2", "Applies TGT quick slot 2.", context.Settings.Command.TargetPresetKey2, false);
            context.AddClientKey("TGT PRESET 3", "Applies TGT quick slot 3.", context.Settings.Command.TargetPresetKey3, false);
            context.AddClientKey("MAP HOLD KEY", "Hold to enlarge the tactical quick map in flight (scroll/+/- zoom, N north-up).", context.Settings.Command.MapHoldKey, false);
            context.AddService<IRadialMenuPage>(new TargetPresetRadialPage());
            context.AddService<IVisorTerrainSettings>(context.Settings.Command);
            context.AddService<ITerrainLandMask>(new TerrainLandMask());
            context.AddService<ITacticalLog>(new TacticalLog());

            PoliticsWire.Posted += headline => TacticalLog.Add(TacticalLogEntry.News, headline);

            ComMapOverlay overlay = context.AddSceneService<ComMapOverlay>(53);

            context.AddService<ComMapOverlay>(overlay);
            context.AddService<IMapProjection>(new MfdMapProjection());
            ThreatMapOverlay threats = context.AddSceneService<ThreatMapOverlay>(54);
            context.AddService<ThreatMapOverlay>(threats);
            RoadMapOverlay roads = context.AddSceneService<RoadMapOverlay>(54);
            roads.Configure(context.Settings.Command);
            context.AddService<RoadMapOverlay>(roads);
            LogisticsMapOverlay logistics = context.AddSceneService<LogisticsMapOverlay>(55);
            context.AddService<LogisticsMapOverlay>(logistics);
            logistics.Configure(context.Settings.Command);
            context.AddSceneService<MapUiManager>(57);
            context.AddSceneService<SettingsMfdPanel>(58)
                .Configure(context.Settings.Command, context.Logger, overlay,
                    context.HostSettings, context.ClientSettings);

            context.AddSceneService<MiscMfdPanel>(58).Configure(context.Settings, context.Logger);
            context.AddSceneService<DroneMfdPanel>(58).Configure(context.Logger);
            context.AddSceneService<TerrainGhostOverlay>(61).Configure(context.Settings.Command);
            context.AddSceneService<MapHoldKey>(62).Configure(context.Settings.Command);

            overlay.Configure(context.Settings.Command);
            threats.Configure(context.Settings.Command);
        }
    }
}
