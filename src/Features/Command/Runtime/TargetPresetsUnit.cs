using System;
using BepInEx.Configuration;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Presentation;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// Loads the Command extension's settings before its other units start, and switches on target filter presets with their
/// hotkeys and cockpit radial menu page.
/// </summary>
internal sealed class TargetPresetsUnit : ExtensionUnit
{
    private readonly Func<ConfigEntry<bool>> enabledProvider;

    public TargetPresetsUnit(Func<ConfigEntry<bool>> enabledProvider = null)
    {
        this.enabledProvider = enabledProvider;
    }

    public override string UnitId => "target-presets";
    public override bool ClientOnly => true;

    public override void Install(ModuleContext ctx)
    {
        var settings = new CommandSettings(ctx, enabledProvider?.Invoke());
        ctx.AddService(settings);
        CommandSettings.Bind(ctx, settings);

        ctx.BindState(
            () =>
            {
                AvConsole.KeyName = code => MfdRailCatalog.For(code).Name;
                AvConsole.KeyIcon = MfdRailCatalog.GlyphOf;
                AvConsole.PressKey = code => MfdRail.Open(code) || (DynamicMap.mapMaximized && MfdPages.Open(code));
                TargetPresetRuntime.Configure(settings);
                MfdMapDeck.Configure(settings);
            },
            () =>
            {
                MfdMapDeck.Configure(null);
                TargetPresetRuntime.Configure(null);
                AvConsole.KeyName = null;
                AvConsole.KeyIcon = null;
                AvConsole.PressKey = null;
            });

        ctx.AddRunner(new TargetPresetHotkeys(settings), TickMask.Frame, NetRole.Any, "command", resetOrder: 49);
        ctx.AddRadialPage(new TargetPresetRadialPage());
    }
}
