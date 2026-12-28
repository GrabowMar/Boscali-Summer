using BepInEx.Configuration;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command;

/// <summary>
/// Entry point of the Command extension: its on/off switch and the units for target presets, the tactical map and the STR
/// command board; not loaded on a dedicated server.
/// </summary>
internal sealed class CommandModule : BoscaliExtension
{
    private ConfigEntry<bool> enabled;

    public override string Id => "command";
    public override string DisplayName => "Command";
    public override string Summary => "Tactical map, MFD dock & STR board";
    public override string Description => "Expanded tactical map, terrain relief, MFD panel dock, drone control board, and strategic command console. Optional synergies with Theater, Support, and Wing.";
    public override bool AffectsBattlefield => false;
    public override bool ClientOnly => true;

    protected override void ConfigureSettings(SettingsRegistry settings)
    {
        enabled = CommandSettings.BindEnabled(settings.Section("Command"));
    }

    protected override bool IsEnabled(SettingsRegistry settings) =>
        enabled == null || enabled.Value;

    protected override ExtensionUnit[] CreateUnits() => new ExtensionUnit[]
    {
        new TargetPresetsUnit(() => enabled),
        new TacticalMapUnit(),
        new StrategicCommandUnit(),
    };
}
