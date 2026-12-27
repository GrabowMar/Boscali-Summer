using BoscaliSummer.Features.Multiplayer.Runtime;

namespace BoscaliSummer.Features.Multiplayer;

internal sealed class MultiplayerModule : BoscaliExtension
{
    public override string Id => "multiplayer";
    public override string DisplayName => "Multiplayer";
    public override string Summary => "Session sync, team comms & map pings";
    public override string Description => "Host-client version handshake, shared host settings, tactical map pings, polls, quick team comms, and spawn priority.";
    public override bool AffectsBattlefield => false;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new SessionSyncUnit(),
        new TeamCommsUnit(),
        new CompatibilityUnit(),
    };
}
