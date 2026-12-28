namespace BoscaliSummer.Features.Multiplayer.Runtime;

/// <summary>
/// Installs the links to other visual and HUD mods on every machine except a dedicated server, polls them twice a second,
/// and gives all effects back to Boscali when switched off.
/// </summary>
internal sealed class CompatibilityUnit : ExtensionUnit
{
    public override string UnitId => "compatibility";
    public override bool ClientOnly => true;

    public override void Install(ModuleContext ctx)
    {
        var compatSettings = new CompatibilitySettings(ctx);
        CompatService service = ctx.AddSceneService<CompatService>(50);
        service.Configure(compatSettings, ctx.ClientSettings, ctx.Logger);
        ctx.Every(0.5f, service.Poll, subsystem: "compatibility", label: "CompatPoll");
        ctx.BindState(service.Enable, () =>
        {
            if (service != null) service.Teardown();
            ForeignMods.ClearYields();
        });
    }
}
