using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Modules.Pmc.Patches;
using BoscaliSummer.Modules.Pmc.Runtime;

namespace BoscaliSummer.Modules.Pmc
{
    internal sealed class PmcModule : IModule
    {
        private static readonly ModuleMetadata Module = new ModuleMetadata("pmc", "Extra sides (PMC, Pirates) and peace for scripted missions");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => PmcPatches.All;

        public void Install(ModuleContext context)
        {
            ExtraSides.Install(context.Settings.Pmc, context.Logger);
            context.OnTeardown(ExtraSides.Uninstall);
        }
    }
}
