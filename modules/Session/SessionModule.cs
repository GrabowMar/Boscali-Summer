using System;
using BoscaliSummer.Core.Config;
using BoscaliSummer.Modules.Session.Networking;
using BoscaliSummer.Core.Modules;

namespace BoscaliSummer.Modules.Session
{
    internal sealed class SessionModule : IModule
    {
        private static readonly ModuleMetadata Module =
            new ModuleMetadata("session", "Multiplayer session handshake and host settings");

        public ModuleMetadata Metadata => Module;

        public Type[] PatchTypes => Type.EmptyTypes;

        public void Install(ModuleContext context)
        {
            context.AddComponent<SessionNet>().Configure(
                HostAuthority.Entries(context.Settings), HostAuthority.Switches(context.Settings));
        }
    }
}
