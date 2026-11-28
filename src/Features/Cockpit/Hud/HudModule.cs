using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Hud.Patches;
using BoscaliSummer.Features.Hud.Presentation;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope.Pages;

namespace BoscaliSummer.Features.Hud
{
    internal sealed class HudModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("hud", "HUD and interface presentation");
        private static readonly Type[] Patches =
        {
            typeof(BoscaliSummer.Core.Fx.FeedStackRecoveryPatch),
            typeof(WingviewCameraPatch), typeof(ShotDetonatePatch), typeof(EventFeedPatch),
            typeof(CueReportPatch), typeof(CueReservePatch), typeof(CueAllocationPatch), typeof(CueScorePatch), typeof(CueBonusPatch),
            typeof(MarkerUpdatePatch), typeof(MarkerPositionPatch), typeof(MarkerJammingPatch), typeof(MarkerColorPatch),
        };

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => Patches;

        public void Install(ModuleContext context)
        {
            HudBoard board = context.AddSceneService<HudBoard>(80);
            board.Configure(context.Settings.TacBoard);
            board.ReducedFlashes = () => context.Settings.Weather.ReducedFlashes.Value;
            context.AddService<IHudBoard>(board);
            context.AddService<IMissileView>(board);
            context.AddService<ITacBoardSettings>(context.Settings.TacBoard);
            context.AddClientSetting("FLIGHT AIDS", "TARGET CAM", "The targeting pod's picture as a card in the bottom-right corner. The cockpit tac screen keeps its own.",
                context.Settings.TacBoard.TargetCam);
            context.AddClientSetting("FLIGHT AIDS", "MISSILE CAM", "A camera on the nose of your newest missile in the air, as a card bottom right. Off also stops that camera rendering.",
                context.Settings.TacBoard.PageMissileCam);
            context.Logger.LogInfo("Hud: TargetCamera=" + BoscaliSummer.Core.Game.NativeCamera.Available);
        }
    }
}
