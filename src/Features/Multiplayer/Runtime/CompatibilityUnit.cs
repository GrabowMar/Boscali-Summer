namespace BoscaliSummer.Features.Multiplayer.Runtime;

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
