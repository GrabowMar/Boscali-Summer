using System;
using BoscaliSummer.Core.Config;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Session.Networking;

namespace BoscaliSummer.Features.Session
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
