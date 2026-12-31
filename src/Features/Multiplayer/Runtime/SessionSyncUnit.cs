using System;
using BoscaliSummer.Features.Multiplayer.Patches;

namespace BoscaliSummer.Features.Multiplayer.Runtime;

/// <summary>
/// Installs the join handshake, player priority at hangars, the fixes for wrecks and parked vehicles on clients, and the
/// host's answer to jettison requests.
/// </summary>
internal sealed class SessionSyncUnit : ExtensionUnit
{
    public override string UnitId => "session-sync";

    public override Type[] PatchTypes => new[]
    {
        typeof(PlayerSpawnPriorityPatch),
        typeof(LateJoinVehicleRegistryPatch),
        typeof(ParkedVehiclePosePatch),
        typeof(ParkedVehicleSendPatch),
        typeof(ParkedVehicleLatePosePatch),
    };

    public override void Install(ModuleContext ctx)
    {
        SessionNet session = ctx.AddComponent<SessionNet>();
        session.Configure(ctx.Registry, ctx.Net, ctx.Logger);
        ctx.AddNetMessage<SessionHello>(SessionNet.WriteHello, SessionNet.ReadHello, onServer: session.ReceiveHello);
        ctx.AddNetMessage<HostSettingsMessage>(SessionNet.WriteSettings, SessionNet.ReadSettings, onClient: session.ReceiveSettings);
        ctx.BindPort(SessionState.SessionSlot, new SessionPortAdapter(session));
        // Registered here, not by the client-only cockpit, so a dedicated server answers it too.
        ctx.AddNetMessage<JettisonRequest>(ExternalStores.Write, ExternalStores.Read, onServer: ExternalStores.Receive);
        ctx.BindPeerDisconnect(ExternalStores.OnPeerDisconnected);
        ctx.OnTeardown(ExternalStores.Clear);
        ctx.Logger.LogInfo("Player spawn priority=server hangar AI eviction");
    }

    private sealed class SessionPortAdapter : ISessionPort
    {
        private readonly SessionNet session;

        public SessionPortAdapter(SessionNet session) => this.session = session;

        public int Peers => session != null ? session.BoscaliPeers : 0;
        public int PeersOnOtherVersion => session != null ? session.PeersOnOtherVersion : 0;
        public string HostVersion => session != null ? session.HostVersion : string.Empty;
        public bool HostSilent => session != null && session.HostSilent;
        public int HostValues => session != null ? session.HostValues : 0;
    }
}
