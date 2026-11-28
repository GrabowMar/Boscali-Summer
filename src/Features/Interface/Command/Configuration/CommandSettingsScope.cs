using BoscaliSummer.Core.Modules;

namespace BoscaliSummer.Features.Command.Configuration
{
    internal static class CommandSettingsScope
    {
        internal static CommandSettings Current { get; private set; }

        internal static void Bind(ModuleContext context)
        {
            Current = context.Settings.Command;
            context.OnTeardown(() => Current = null);
        }
    }
}
