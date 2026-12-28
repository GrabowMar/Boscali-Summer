namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>
/// Registers the chaff and laser designator switch messages between pilots and host; the only Cockpit unit that also runs
/// on a dedicated server.
/// </summary>
internal sealed class ChaffAndLaserNetUnit : ExtensionUnit
{
    public override string UnitId => "chaff-and-laser-net";

    // Runs on dedicated servers too so a joined pilot's chaff and laser switch reach the host.
    public override void Install(ModuleContext ctx)
    {
        ChaffDispenser chaff = ctx.AddSceneService<ChaffDispenser>(51);
        ctx.AddService(chaff);
        ctx.Every(ChaffDispenser.ServiceSeconds, chaff.ServiceAll, unscaled: false, label: "ChaffService");
        ctx.AddRunner(new LaserSwitchNet.SceneService(), TickMask.None, resetOrder: 51);
        ctx.BindPeerDisconnect(LaserSwitchNet.OnPeerDisconnected);
        ctx.AddNetMessage<LaserSwitchMessage>(LaserSwitchNet.Write, LaserSwitchNet.Read,
            onServer: LaserSwitchNet.FromPilot, onClient: LaserSwitchNet.FromHost);
        ctx.AddNetMessage<ChaffFireMessage>(ChaffDispenser.Write, ChaffDispenser.Read,
            onServer: chaff.FromPilot, onClient: chaff.FromHost);
        ctx.BindState(null, LaserSwitchNet.Reset);
    }
}
