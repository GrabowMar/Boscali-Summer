using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Command.Presentation;
using BoscaliSummer.Features.Command.Presentation.MapUi;
using BoscaliSummer.Features.Command.Presentation.Str;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command
{
    internal sealed class StrategicCommandModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("strategic-command", "Strategic command", "command");

        public ModuleMetadata Metadata => Module;
        public Type[] PatchTypes => Type.EmptyTypes;

        public void Install(ModuleContext context)
        {
            StrViewHub hub = context.AddSceneService<StrViewHub>(55);
            hub.Configure(context.Settings.Command);
            context.AddSceneService<StrMfdPanel>(56)
                .Configure(context.Settings.Command, hub, context.Logger);
            context.AddSceneService<FactionResourceRecorder>(59);
            context.AddSceneService<StrMapOverlay>(60);
        }
    }
}
